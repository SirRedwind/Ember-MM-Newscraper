' ################################################################################
' #                             EMBER MEDIA MANAGER                              #
' ################################################################################
' ################################################################################
' # This file is part of Ember Media Manager.                                    #
' #                                                                              #
' # Ember Media Manager is free software: you can redistribute it and/or modify  #
' # it under the terms of the GNU General Public License as published by         #
' # the Free Software Foundation, either version 3 of the License, or            #
' # (at your option) any later version.                                          #
' #                                                                              #
' # Ember Media Manager is distributed in the hope that it will be useful,       #
' # but WITHOUT ANY WARRANTY; without even the implied warranty of               #
' # MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE.  See the                #
' # GNU General Public License for more details.                                 #
' #                                                                              #
' # You should have received a copy of the GNU General Public License            #
' # along with Ember Media Manager.  If not, see <http://www.gnu.org/licenses/>. #
' ################################################################################

Imports EmberAPI

''' <summary>
''' Remembers what happened to each item of a scrape, so nothing is skipped or fails without a message
''' </summary>
Public Class ScrapeReport

    Private Const NamesPerReason As Integer = 8

    Private ReadOnly _contentType As Enums.ContentType
    Private ReadOnly _scrapeType As Enums.ScrapeType
    Private ReadOnly _failures As New List(Of KeyValuePair(Of String, String))
    Private _currentFailed As Boolean
    Private _saveErrors As Integer

    Public Sub New(ByVal contentType As Enums.ContentType, ByVal scrapeType As Enums.ScrapeType)
        _contentType = contentType
        _scrapeType = scrapeType
    End Sub

    ''' <summary>
    ''' Items that belong to the requested scrape (selected, new, marked...), locked ones included
    ''' </summary>
    Public Property Requested As Integer
    Public Property Total As Integer
    Public Property Finished As Integer
    Public Property CurrentName As String = String.Empty
    Public Property CancelledByUser As Boolean
    Public ReadOnly Property Locked As New List(Of String)

    Public ReadOnly Property HasFailures As Boolean
        Get
            Return _failures.Count > 0
        End Get
    End Property

    Public ReadOnly Property IsSingle As Boolean
        Get
            Return _scrapeType = Enums.ScrapeType.SingleScrape OrElse _scrapeType = Enums.ScrapeType.SingleAuto OrElse _scrapeType = Enums.ScrapeType.SingleField
        End Get
    End Property

    Public Sub BeginItem(ByVal name As String)
        CurrentName = name
        _currentFailed = False
        _saveErrors = ErrorCollector.SaveErrors
    End Sub

    Public Sub ItemSaved()
        If ErrorCollector.SaveErrors > _saveErrors Then Fail(FilesNotSavedText)
        If Not _currentFailed Then Finished += 1
    End Sub

    Public Shared ReadOnly Property FilesNotSavedText As String
        Get
            Return Master.eLang.GetString(99999, "Some NFO or image files could not be saved. Check that the drive is connected and has room")
        End Get
    End Property

    Public Sub Fail(ByVal reason As String)
        _currentFailed = True
        _failures.Add(New KeyValuePair(Of String, String)(CurrentName, reason))
    End Sub

    Public Sub Fail(ByVal outcome As ModulesManager.MetadataScrapeOutcome)
        Fail(ReasonFor(outcome))
    End Sub

    Private Function ReasonFor(ByVal outcome As ModulesManager.MetadataScrapeOutcome) As String
        Select Case outcome
            Case ModulesManager.MetadataScrapeOutcome.NoResult
                Return Master.eLang.GetString(99999, "No enabled scraper found it")
            Case ModulesManager.MetadataScrapeOutcome.RetrievalFailed
                Return Master.eLang.GetString(99999, "A website did not answer or reported an error. Try again later")
            Case ModulesManager.MetadataScrapeOutcome.Offline
                Return Master.eLang.GetString(99999, "The files could not be reached. Check that the drive is connected")
            Case ModulesManager.MetadataScrapeOutcome.UnconfirmedIdentity
                Return Master.eLang.GetString(99999, "Ember could not confirm which title this is")
            Case Else
                If _scrapeType.ToString.EndsWith("Ask") Then Return Master.eLang.GetString(99999, "No title was chosen")
                Return Master.eLang.GetString(99999, "No sure match was found. Scrape it on its own to choose the title")
        End Select
    End Function

    ''' <summary>
    ''' Explains why a scrape has nothing to do and how to go on
    ''' </summary>
    Public Function GetNothingToDoText() As String
        If Locked.Count > 0 Then
            Return String.Concat(
                If(Locked.Count = 1,
                   String.Format(Master.eLang.GetString(99999, "Nothing was scraped, because ""{0}"" is locked."), Locked(0)),
                   String.Format(Master.eLang.GetString(99999, "Nothing was scraped, because all {0} {1} are locked."), Locked.Count.ToString("N0"), GetNoun(Locked.Count))),
                Environment.NewLine, Environment.NewLine, UnlockHint)
        End If

        Dim type = _scrapeType.ToString
        If Requested = 0 Then
            Dim text As String
            If type.StartsWith("New") Then
                text = Master.eLang.GetString(99999, "There are no {0} marked as new.")
            ElseIf type.StartsWith("Marked") Then
                text = Master.eLang.GetString(99999, "There are no marked {0}.")
            ElseIf type.StartsWith("Filter") Then
                text = Master.eLang.GetString(99999, "The current filter shows no {0}.")
            ElseIf type.StartsWith("Selected") OrElse type.StartsWith("Single") Then
                text = Master.eLang.GetString(99999, "There are no {0} selected.")
            Else
                text = Master.eLang.GetString(99999, "There are no {0} in the list.")
            End If
            Return String.Concat(Master.eLang.GetString(99999, "Nothing was scraped."), " ", String.Format(text, GetNoun(2)))
        End If

        If type.StartsWith("Missing") Then
            Return Master.eLang.GetString(99999, "Nothing was scraped. Nothing is missing that Ember is set up to scrape. Image types that are turned off in the settings are not counted.")
        End If
        Return Master.eLang.GetString(99999, "Nothing was scraped. What you chose is turned off in the settings, or no scraper is enabled for it. Look under Edit > Settings.")
    End Function

    ''' <summary>
    ''' One line for the status bar
    ''' </summary>
    Public Function GetStatusText() As String
        Dim text = String.Format(Master.eLang.GetString(99999, "{0} of {1} {2} scraped."), Finished.ToString("N0"), Total.ToString("N0"), GetNoun(Total))
        Return If(CancelledByUser, String.Concat(Master.eLang.GetString(99999, "Stopped."), " ", text, " ", Master.eLang.GetString(99999, "What was finished is kept.")), text)
    End Function

    ''' <summary>
    ''' What did not happen, grouped by reason. Empty if everything went well.
    ''' </summary>
    Public Function GetProblemText() As String
        Dim parts As New List(Of String)
        For Each group In _failures.GroupBy(Function(f) f.Value)
            Dim names = group.Select(Function(f) f.Key).Distinct.ToList
            parts.Add(String.Concat(group.Key, ":", Environment.NewLine, JoinNames(names)))
        Next

        If Not IsSingle Then
            If Locked.Count > 0 AndAlso Not CancelledByUser Then
                parts.Add(String.Concat(String.Format(If(Locked.Count = 1, Master.eLang.GetString(99999, "{0} {1} was skipped, because it is locked."),
                                                         Master.eLang.GetString(99999, "{0} {1} were skipped, because they are locked.")), Locked.Count.ToString("N0"), GetNoun(Locked.Count)),
                                        If(Locked.Count <= NamesPerReason, String.Concat(Environment.NewLine, JoinNames(Locked)), String.Empty),
                                        Environment.NewLine, UnlockHint))
            End If
            If parts.Count > 0 Then parts.Insert(0, GetStatusText)
        End If
        Return String.Join(String.Concat(Environment.NewLine, Environment.NewLine), parts)
    End Function

    Private Function JoinNames(ByVal names As List(Of String)) As String
        Dim text = String.Join(Environment.NewLine, names.Take(NamesPerReason).Select(Function(f) String.Concat("    ", f)))
        If names.Count <= NamesPerReason Then Return text
        Return String.Concat(text, Environment.NewLine, "    ", String.Format(Master.eLang.GetString(99999, "... and {0} more"), (names.Count - NamesPerReason).ToString("N0")))
    End Function

    Private Shared ReadOnly Property UnlockHint As String
        Get
            Return Master.eLang.GetString(99999, "To scrape locked ones, select them, right-click and choose Unlock first.")
        End Get
    End Property

    Private Function GetNoun(ByVal count As Integer) As String
        Select Case _contentType
            Case Enums.ContentType.Movie
                Return If(count = 1, "movie", "movies")
            Case Enums.ContentType.MovieSet
                Return If(count = 1, "movie set", "movie sets")
            Case Enums.ContentType.TVEpisode
                Return If(count = 1, "episode", "episodes")
            Case Enums.ContentType.TVSeason
                Return If(count = 1, "season", "seasons")
            Case Else
                Return If(count = 1, "TV show", "TV shows")
        End Select
    End Function

    ''' <summary>
    ''' True if a scrape that only asks for images has found none
    ''' </summary>
    Public Shared Function HasNoImages(ByVal images As MediaContainers.SearchResultsContainer) As Boolean
        With images
            Return .EpisodeFanarts.Count + .EpisodePosters.Count + .SeasonBanners.Count + .SeasonFanarts.Count + .SeasonLandscapes.Count + .SeasonPosters.Count +
                .MainBanners.Count + .MainCharacterArts.Count + .MainClearArts.Count + .MainClearLogos.Count + .MainDiscArts.Count + .MainFanarts.Count +
                .MainKeyarts.Count + .MainLandscapes.Count + .MainPosters.Count = 0
        End With
    End Function

End Class
