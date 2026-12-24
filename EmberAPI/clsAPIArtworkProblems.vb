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

''' <summary>
''' Images that could not be downloaded or saved since the user was last told
''' </summary>
Public NotInheritable Class ArtworkProblems

    Private Shared ReadOnly _items As New List(Of String)

    Private Sub New()
    End Sub

    Friend Shared Sub Add(ByVal element As Database.DBElement, ByVal artType As String)
        Dim text As String = String.Format("{0}: {1}", GetTitle(element), artType)
        SyncLock _items
            If Not _items.Contains(text) Then _items.Add(text)
        End SyncLock
    End Sub

    ''' <summary>
    ''' Returns the collected images and starts a new list
    ''' </summary>
    Public Shared Function TakeAll() As List(Of String)
        SyncLock _items
            Dim result = _items.ToList
            _items.Clear()
            Return result
        End SyncLock
    End Function

    Private Shared Function GetTitle(ByVal element As Database.DBElement) As String
        Dim show As String = If(element.TVShow Is Nothing, String.Empty, element.TVShow.Title)
        Select Case element.ContentType
            Case Enums.ContentType.Movie
                Return If(element.Movie Is Nothing, String.Empty, element.Movie.Title)
            Case Enums.ContentType.MovieSet
                Return If(element.MovieSet Is Nothing, String.Empty, element.MovieSet.Title)
            Case Enums.ContentType.TVSeason
                Return If(element.TVSeason Is Nothing, show, String.Format("{0}, {1}", show, StringUtils.FormatSeasonTitle(element.TVSeason.Season)))
            Case Enums.ContentType.TVEpisode
                Return If(element.TVEpisode Is Nothing, show, String.Format("{0} S{1:00}E{2:00}", show, element.TVEpisode.Season, element.TVEpisode.Episode))
            Case Else
                Return show
        End Select
    End Function

End Class
