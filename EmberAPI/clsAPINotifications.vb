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


Public Class Notifications

#Region "Events"

    Public Shared Event ShowNotification(ByVal timeout As Integer, ByVal title As String, ByVal message As String, ByVal icon As Windows.Forms.ToolTipIcon)

#End Region 'Events

#Region "Enumerations"

    Public Enum Type As Integer
        Added_Movie
        Added_Movieset
        Added_TVEpisode
        Added_TVShow
        [Error]
        Information
        Scraped_Movie
        Scraped_Movieset
        Scraped_TVEpisode
        Scraped_TVSeason
        Scraped_TVShow
        Warning
    End Enum

#End Region 'Enumerations

#Region "Methods"

    ''' <summary>
    ''' Notifications of the same kind that follow each other. The first ones are shown, the others are counted and shown as one at the end.
    ''' </summary>
    Private Class Group

        Public Property Count As Integer
        Public Property LastAdded As Date
        Public Property Number As Integer
        Public Property Summary As Func(Of Integer, String)
        Public Property Title As String
        Public Property Type As Type

    End Class

    Public Const ShownOfGroup As Integer = 3
    Private Const QuietSeconds As Integer = 30
    Private Shared ReadOnly _groups As New Dictionary(Of String, Group)
    Private Shared _groupTimer As Threading.Timer
    ''' <summary>
    ''' Shows a notification that can come many times in a row
    ''' </summary>
    ''' <param name="groupName">Notifications with the same name are counted together</param>
    ''' <param name="amount">Number of items this notification stands for</param>
    ''' <param name="summary">Text for all items, gets their number</param>
    Public Shared Sub NewGroupedNotification(ByVal type As Type, ByVal title As String, ByVal message As String, ByVal groupName As String,
                                             ByVal amount As Integer, ByVal summary As Func(Of Integer, String))
        If Not IsEnabled(type) Then Return
        Dim isShown As Boolean
        SyncLock _groups
            Dim group As Group = Nothing
            If Not _groups.TryGetValue(groupName, group) Then
                group = New Group
                _groups.Add(groupName, group)
            End If
            group.Number += 1
            group.LastAdded = Date.UtcNow
            group.Type = type
            group.Title = title
            group.Summary = summary
            isShown = group.Number <= ShownOfGroup
            If Not isShown Then group.Count += amount
            If _groupTimer Is Nothing Then _groupTimer = New Threading.Timer(Sub(state) FinishQuietGroups(), Nothing, 5000, 5000)
        End SyncLock
        If isShown Then Show(type, title, message)
    End Sub
    ''' <summary>
    ''' Shows the number of those that have not been shown, called at the end of an update or a scrape
    ''' </summary>
    Public Shared Sub FinishGroups(ByVal ParamArray types As Type())
        FinishGroups(Function(f) types.Contains(f.Type))
    End Sub

    Private Shared Sub FinishQuietGroups()
        FinishGroups(Function(f) (Date.UtcNow - f.LastAdded).TotalSeconds >= QuietSeconds)
    End Sub

    Private Shared Sub FinishGroups(ByVal isFinished As Func(Of Group, Boolean))
        Dim finished As List(Of KeyValuePair(Of String, Group))
        SyncLock _groups
            finished = _groups.Where(Function(f) isFinished(f.Value)).ToList
            finished.ForEach(Sub(f) _groups.Remove(f.Key))
            If _groups.Count = 0 AndAlso _groupTimer IsNot Nothing Then
                _groupTimer.Dispose()
                _groupTimer = Nothing
            End If
        End SyncLock
        For Each group In finished.Select(Function(f) f.Value).Where(Function(f) f.Count > 0)
            Show(group.Type, group.Title, group.Summary(group.Count))
        Next
    End Sub

    Private Shared Function GetSummary(ByVal type As Type) As Func(Of Integer, String)
        Select Case type
            Case Type.Added_Movie, Type.Added_Movieset, Type.Added_TVEpisode, Type.Added_TVShow
                Return Function(count) String.Format(Master.eLang.GetString(99999, "{0} more added"), count)
            Case Type.Scraped_Movie, Type.Scraped_Movieset, Type.Scraped_TVEpisode, Type.Scraped_TVSeason, Type.Scraped_TVShow
                Return Function(count) String.Format(Master.eLang.GetString(99999, "{0} more scraped"), count)
            Case Else
                Return Nothing
        End Select
    End Function

    Private Shared Function IsEnabled(ByVal type As Type) As Boolean
        With Master.eSettings
            Select Case type
                Case Type.Added_Movie
                    Return .GeneralNotificationAddedMovie
                Case Type.Added_Movieset
                    Return .GeneralNotificationAddedMovieset
                Case Type.Added_TVEpisode
                    Return .GeneralNotificationAddedTVEpisode
                Case Type.Added_TVShow
                    Return .GeneralNotificationAddedTVShow
                Case Type.Error
                    Return .GeneralNotificationError
                Case Type.Information
                    Return .GeneralNotificationInformation
                Case Type.Scraped_Movie
                    Return .GeneralNotificationScrapedMovie
                Case Type.Scraped_Movieset
                    Return .GeneralNotificationScrapedMovieset
                Case Type.Scraped_TVEpisode
                    Return .GeneralNotificationScrapedTVEpisode
                Case Type.Scraped_TVSeason
                    Return .GeneralNotificationScrapedTVSeason
                Case Type.Scraped_TVShow
                    Return .GeneralNotificationScrapedTVShow
                Case Type.Warning
                    Return .GeneralNotificationWarning
                Case Else
                    Return False
            End Select
        End With
    End Function

    Public Shared Sub NewNotification(ByVal [type] As Type, ByVal message As String)
        NewNotification(type, String.Empty, message)
    End Sub

    Public Shared Sub NewNotification(ByVal [type] As Type, ByVal title As String, ByVal message As String)
        If Not IsEnabled(type) Then Return
        Dim summary = GetSummary(type)
        If summary Is Nothing Then
            Show(type, title, message)
        Else
            NewGroupedNotification(type, title, message, type.ToString, 1, summary)
        End If
    End Sub

    Private Shared Sub Show(ByVal [type] As Type, ByVal title As String, ByVal message As String)
        Dim iTimeout As Integer = 5000
        Dim nIcon As Windows.Forms.ToolTipIcon = Windows.Forms.ToolTipIcon.Info
        Dim strTitle As String = title
        Select Case type
            Case Type.Added_Movie
                strTitle = If(Not String.IsNullOrEmpty(title), title, Master.eLang.GetString(817, "New Movie Added"))
            Case Type.Added_Movieset
                strTitle = If(Not String.IsNullOrEmpty(title), title, Master.eLang.GetString(477, "New MovieSet Added"))
            Case Type.Added_TVEpisode
                strTitle = If(Not String.IsNullOrEmpty(title), title, Master.eLang.GetString(818, "New Episode Added"))
            Case Type.Added_TVShow
                strTitle = If(Not String.IsNullOrEmpty(title), title, Master.eLang.GetString(476, "New Show Added"))
            Case Type.Error
                iTimeout = 15000
                nIcon = Windows.Forms.ToolTipIcon.Error
            Case Type.Information
            Case Type.Scraped_Movie
                strTitle = If(Not String.IsNullOrEmpty(title), title, Master.eLang.GetString(813, "Movie Scraped"))
            Case Type.Scraped_Movieset
                strTitle = If(Not String.IsNullOrEmpty(title), title, Master.eLang.GetString(1204, "MovieSet Scraped"))
            Case Type.Scraped_TVEpisode
                strTitle = If(Not String.IsNullOrEmpty(title), title, Master.eLang.GetString(883, "Episode Scraped"))
            Case Type.Scraped_TVSeason
                strTitle = If(Not String.IsNullOrEmpty(title), title, Master.eLang.GetString(247, "Season Scraped"))
            Case Type.Scraped_TVShow
                strTitle = If(Not String.IsNullOrEmpty(title), title, Master.eLang.GetString(248, "Show Scraped"))
            Case Type.Warning
                iTimeout = 15000
                nIcon = Windows.Forms.ToolTipIcon.Warning
        End Select
        RaiseEvent ShowNotification(iTimeout, strTitle, message, nIcon)
    End Sub

#End Region 'Methods

End Class