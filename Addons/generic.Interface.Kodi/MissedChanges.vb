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
Imports System.IO
Imports System.Xml.Serialization
Imports NLog

''' <summary>
''' A change that a Kodi did not get, because it was switched off
''' </summary>
Public Class MissedChange

    Public Property Host As String = String.Empty
    Public Property Address As String = String.Empty
    Public Property Type As Enums.ModuleEventType
    Public Property ID As Long = -1
    Public Property ShowID As Long = -1
    ''' <summary>
    ''' A show with its seasons and episodes, or a season with its episodes
    ''' </summary>
    Public Property Complete As Boolean
    Public Property Title As String = String.Empty
    Public Property Filename As String = String.Empty
    Public Property ShowPath As String = String.Empty
    Public Property Season As Integer = -1
    Public Property Episode As Integer = -1
    <XmlIgnore>
    Public Property Failures As Integer

    Public Sub New()
    End Sub

    Friend Sub New(ByVal host As KodiInterface.Host, ByVal type As Enums.ModuleEventType, ByVal element As Database.DBElement)
        Me.Host = host.Label
        Address = AddressOfHost(host)
        Me.Type = type
        ID = element.ID
        ShowID = element.ShowID
        Complete = element.EpisodesSpecified OrElse element.SeasonsSpecified
        Filename = If(element.Filename, String.Empty)
        ShowPath = If(element.ShowPath, String.Empty)
        Dim name = String.Empty
        Select Case element.ContentType
            Case Enums.ContentType.Movie
                name = element.Movie.Title
            Case Enums.ContentType.TVEpisode
                name = element.TVEpisode.Title
                Season = element.TVEpisode.Season
                Episode = element.TVEpisode.Episode
            Case Enums.ContentType.TVSeason
                Season = element.TVSeason.Season
            Case Enums.ContentType.TVShow
                ShowID = element.ID
                name = element.TVShow.Title
        End Select
        'a control character cannot be written to an XML file
        Title = New String(If(name, String.Empty).Where(Function(f) Xml.XmlConvert.IsXmlChar(f)).ToArray)
    End Sub

    Friend Shared Function AddressOfHost(ByVal host As KodiInterface.Host) As String
        Return String.Concat(host.Address, ":", host.Port)
    End Function

    Friend ReadOnly Property IsRemoval As Boolean
        Get
            Return Type = Enums.ModuleEventType.Remove_Movie OrElse Type = Enums.ModuleEventType.Remove_TVEpisode OrElse Type = Enums.ModuleEventType.Remove_TVShow
        End Get
    End Property
    ''' <summary>
    ''' Several changes of an item are sent once
    ''' </summary>
    Friend Function IsSameItem(ByVal other As MissedChange) As Boolean
        If Not Host = other.Host OrElse Not Kind = other.Kind Then Return False
        'seasons do not keep their ID
        Return If(Kind = Enums.ContentType.TVSeason, ShowID = other.ShowID AndAlso Season = other.Season, ID = other.ID)
    End Function

    Private ReadOnly Property Kind As Enums.ContentType
        Get
            Select Case Type
                Case Enums.ModuleEventType.Sync_Movie, Enums.ModuleEventType.Remove_Movie
                    Return Enums.ContentType.Movie
                Case Enums.ModuleEventType.Sync_MovieSet
                    Return Enums.ContentType.MovieSet
                Case Enums.ModuleEventType.Sync_TVEpisode, Enums.ModuleEventType.Remove_TVEpisode
                    Return Enums.ContentType.TVEpisode
                Case Enums.ModuleEventType.Sync_TVSeason
                    Return Enums.ContentType.TVSeason
                Case Else
                    Return Enums.ContentType.TVShow
            End Select
        End Get
    End Property
    ''' <summary>
    ''' The item as it is now in Ember, not as it was when the Kodi missed it
    ''' </summary>
    ''' <returns>Nothing if there is nothing left to send</returns>
    Friend Function LoadElement() As Database.DBElement
        If IsRemoval Then
            'it has been added to Ember again
            If FindByPath() > -1 Then Return Nothing
            Dim element As New Database.DBElement(Kind) With {.ID = ID, .ShowID = ShowID, .Filename = Filename, .ShowPath = ShowPath, .Source = New Database.DBSource}
            Select Case Kind
                Case Enums.ContentType.Movie
                    element.Movie = New MediaContainers.Movie With {.Title = Title}
                Case Enums.ContentType.TVEpisode
                    element.TVEpisode = New MediaContainers.EpisodeDetails With {.Title = Title, .Season = Season, .Episode = Episode}
                    element.TVShow = New MediaContainers.TVShow With {.Title = Path.GetFileName(ShowPath.TrimEnd("\"c, "/"c))}
                Case Enums.ContentType.TVShow
                    element.TVShow = New MediaContainers.TVShow With {.Title = Title}
            End Select
            Return element
        End If

        Dim current = FindByID()
        If current = -1 Then current = FindByPath()
        If current = -1 Then Return Nothing
        Select Case Kind
            Case Enums.ContentType.Movie
                Return Master.DB.Load_Movie(current)
            Case Enums.ContentType.MovieSet
                Return Master.DB.Load_Movieset(current)
            Case Enums.ContentType.TVEpisode
                Return Master.DB.Load_TVEpisode(current, True)
            Case Enums.ContentType.TVSeason
                Return Master.DB.Load_TVSeason(current, True, Complete)
            Case Else
                Return Master.DB.Load_TVShow(current, Complete, Complete)
        End Select
    End Function

    Private Function FindByID() As Long
        Select Case Kind
            Case Enums.ContentType.Movie
                Return Find("SELECT idMovie FROM movie WHERE idMovie=?;", ID)
            Case Enums.ContentType.MovieSet
                Return Find("SELECT idSet FROM sets WHERE idSet=?;", ID)
            Case Enums.ContentType.TVEpisode
                Return Find("SELECT idEpisode FROM episode WHERE idEpisode=? AND idFile<>-1;", ID)
            Case Enums.ContentType.TVSeason
                Return Find("SELECT idSeason FROM seasons WHERE idShow=? AND Season=?;", ShowID, Season)
            Case Else
                Return Find("SELECT idShow FROM tvshow WHERE idShow=?;", ID)
        End Select
    End Function
    ''' <summary>
    ''' An item that was removed from Ember and added again has a new ID
    ''' </summary>
    Private Function FindByPath() As Long
        Select Case Kind
            Case Enums.ContentType.Movie
                Return Find("SELECT idMovie FROM movie WHERE MoviePath=?;", Filename)
            Case Enums.ContentType.TVEpisode
                Return Find("SELECT e.idEpisode FROM episode e JOIN files f ON f.idFile=e.idFile WHERE f.strFilename=? AND e.Season=? AND e.Episode=?;", Filename, Season, Episode)
            Case Enums.ContentType.TVShow
                Return Find("SELECT idShow FROM tvshow WHERE TVShowPath=?;", ShowPath)
            Case Else
                Return -1
        End Select
    End Function

    Private Shared Function Find(ByVal query As String, ParamArray values As Object()) As Long
        Using sqlCommand = Master.DB.MyVideosDBConn.CreateCommand
            sqlCommand.CommandText = query
            For Each value In values
                sqlCommand.Parameters.AddWithValue(Nothing, value)
            Next
            Dim result = sqlCommand.ExecuteScalar
            Return If(result Is Nothing OrElse DBNull.Value.Equals(result), -1, Convert.ToInt64(result))
        End Using
    End Function

End Class

''' <summary>
''' The changes that switched off Kodis missed. They are kept in the profile until they have been sent.
''' </summary>
Friend Class MissedChanges

    Shared logger As Logger = LogManager.GetCurrentClassLogger()

    Private Const SaveAfterSeconds As Integer = 5
    Private ReadOnly _path As String
    Private ReadOnly _items As New List(Of MissedChange)
    Private _unsaved As Boolean
    Private _lastSave As Date

    Friend Sub New(ByVal path As String)
        _path = path
        If Not File.Exists(_path) Then Return
        Try
            Using reader As New StreamReader(_path)
                _items.AddRange(DirectCast(New XmlSerializer(GetType(List(Of MissedChange))).Deserialize(reader), List(Of MissedChange)))
            End Using
        Catch ex As Exception
            logger.Error(ex, String.Format("The list of missed Kodi changes could not be read: {0}", _path))
            Try
                File.Copy(_path, String.Concat(_path, ".bad"), True)
            Catch copyError As Exception
                logger.Warn(copyError.Message)
            End Try
        End Try
    End Sub

    Friend Sub Add(ByVal item As MissedChange)
        SyncLock _items
            Dim index = _items.FindIndex(Function(f) f.IsSameItem(item))
            If index = -1 Then
                _items.Add(item)
            Else
                'the changed show alone must not replace the show with its episodes
                item.Complete = item.Complete OrElse (_items(index).Complete AndAlso Not item.IsRemoval)
                _items(index) = item
            End If
            _unsaved = True
        End SyncLock
    End Sub

    Friend Sub Remove(ByVal item As MissedChange)
        SyncLock _items
            If _items.Remove(item) Then _unsaved = True
        End SyncLock
    End Sub

    Friend Sub RemoveAll(ByVal match As Predicate(Of MissedChange))
        SyncLock _items
            If _items.RemoveAll(match) > 0 Then _unsaved = True
        End SyncLock
    End Sub

    Friend Function ToList() As List(Of MissedChange)
        SyncLock _items
            Return _items.ToList
        End SyncLock
    End Function
    ''' <summary>
    ''' Thousands of changes in a row do not write the file each time
    ''' </summary>
    Friend Sub Save(ByVal now As Boolean)
        SyncLock _items
            If Not _unsaved OrElse (Not now AndAlso (Date.UtcNow - _lastSave).TotalSeconds < SaveAfterSeconds) Then Return
            _lastSave = Date.UtcNow
            Try
                If _items.Count = 0 Then
                    File.Delete(_path)
                Else
                    Dim temporary = String.Concat(_path, ".tmp")
                    Using writer As New StreamWriter(temporary)
                        Call New XmlSerializer(GetType(List(Of MissedChange))).Serialize(writer, _items)
                    End Using
                    'a crash leaves either the old or the new list
                    If File.Exists(_path) Then
                        File.Replace(temporary, _path, Nothing)
                    Else
                        File.Move(temporary, _path)
                    End If
                End If
                _unsaved = False
            Catch ex As Exception
                logger.Error(ex, "The list of missed Kodi changes could not be saved")
            End Try
        End SyncLock
    End Sub

End Class
