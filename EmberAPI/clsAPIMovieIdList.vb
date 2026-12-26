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

Imports System.Data.SQLite
Imports System.Globalization
Imports System.IO
Imports NLog

''' <summary>
''' A text file with the IDs of movies: movie file, TMDB ID and IMDb ID, separated by tabs
''' </summary>
Public Class MovieIdList

    Public Enum State
        ''' <summary>The movie has no ID yet</summary>
        [New]
        ''' <summary>The movie has an ID of the list and none that differs</summary>
        Same
        ''' <summary>The movie has another ID, which is kept</summary>
        Different
        ''' <summary>There is no such movie in the library</summary>
        Unknown
    End Enum

    Public Class Item
        Public Property Path As String
        Public Property TMDbId As Integer = -1
        Public Property IMDbId As String = String.Empty
        Public Property ID As Long = -1
        Public Property State As State = State.Unknown
    End Class

    Public Const Header As String = "Movie file" & vbTab & "TMDB ID" & vbTab & "IMDb ID"

    Private Sub New()
    End Sub

    ''' <exception cref="InvalidDataException">The file is not such a list or a line is wrong. Nothing of it can be used.</exception>
    Public Shared Function Read(ByVal path As String) As List(Of Item)
        Dim result As New List(Of Item)
        Dim paths As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim lines = File.ReadAllLines(path)
        If lines.Length = 0 OrElse lines(0).TrimEnd <> Header Then Throw New InvalidDataException(String.Format(Master.eLang.GetString(99999, "The first line has to be: {0}"), Header.Replace(vbTab, " <Tab> ")))
        For i = 1 To lines.Length - 1
            If String.IsNullOrWhiteSpace(lines(i)) Then Continue For
            Dim parts = lines(i).Split(vbTab(0)).Select(Function(f) f.Trim).ToArray
            Dim item As New Item With {.Path = parts(0)}
            Dim isValid = parts(0).Length > 0 AndAlso parts.Length <= 3
            If isValid AndAlso parts.Length > 1 AndAlso parts(1).Length > 0 Then
                Dim number As Integer
                isValid = Integer.TryParse(parts(1), NumberStyles.None, CultureInfo.InvariantCulture, number) AndAlso number > 0
                item.TMDbId = number
            End If
            If isValid AndAlso parts.Length > 2 AndAlso parts(2).Length > 0 Then
                item.IMDbId = IMDbRatings.CleanId(parts(2))
                isValid = item.IMDbId IsNot Nothing
            End If
            If Not isValid OrElse (item.TMDbId = -1 AndAlso String.IsNullOrEmpty(item.IMDbId)) OrElse Not paths.Add(item.Path) Then
                Throw New InvalidDataException(String.Format(Master.eLang.GetString(99999, "Line {0} is wrong: {1}"), i + 1, lines(i).Trim))
            End If
            result.Add(item)
        Next
        If result.Count = 0 Then Throw New InvalidDataException(Master.eLang.GetString(99999, "There are no movies in the list."))
        Return result
    End Function

End Class

Partial Public Class Database

    ''' <summary>
    ''' Looks for the movies of the list, nothing is changed
    ''' </summary>
    Public Sub MovieIdList_Compare(ByVal items As IEnumerable(Of MovieIdList.Item))
        Dim movies As New Dictionary(Of String, Tuple(Of Long, String, String))(StringComparer.OrdinalIgnoreCase)
        Using command = _myvideosDBConn.CreateCommand()
            command.CommandText = "SELECT m.idMovie AS id, m.MoviePath AS path, " &
                "(SELECT value FROM uniqueid WHERE media_id=m.idMovie AND media_type='movie' AND type='tmdb') AS tmdb, " &
                "(SELECT value FROM uniqueid WHERE media_id=m.idMovie AND media_type='movie' AND type='imdb') AS imdb FROM movie m;"
            Using reader = command.ExecuteReader()
                While reader.Read
                    movies(reader("path").ToString) = Tuple.Create(CLng(reader("id")), reader("tmdb").ToString.Trim, reader("imdb").ToString.Trim)
                End While
            End Using
        End Using
        For Each item In items
            Dim movie As Tuple(Of Long, String, String) = Nothing
            If Not movies.TryGetValue(item.Path, movie) Then
                item.ID = -1
                item.State = MovieIdList.State.Unknown
                Continue For
            End If
            item.ID = movie.Item1
            Dim hasTMDb = movie.Item2.Length > 0, hasIMDb = movie.Item3.Length > 0
            Dim sameTMDb = hasTMDb AndAlso movie.Item2 = item.TMDbId.ToString(CultureInfo.InvariantCulture)
            Dim sameIMDb = hasIMDb AndAlso Not String.IsNullOrEmpty(item.IMDbId) AndAlso IMDbRatings.CleanId(movie.Item3) = item.IMDbId
            If Not hasTMDb AndAlso Not hasIMDb Then
                item.State = MovieIdList.State.New
            ElseIf (hasTMDb AndAlso item.TMDbId <> -1 AndAlso Not sameTMDb) OrElse (hasIMDb AndAlso Not String.IsNullOrEmpty(item.IMDbId) AndAlso Not sameIMDb) OrElse Not (sameTMDb OrElse sameIMDb) Then
                item.State = MovieIdList.State.Different
            Else
                item.State = MovieIdList.State.Same
            End If
        Next
    End Sub

    ''' <summary>
    ''' Stores the IDs of the movies that have none, all or nothing. NFO files are not changed.
    ''' </summary>
    ''' <exception cref="DatabaseBackupException">There is no backup, so nothing has been changed.</exception>
    Public Sub MovieIdList_Apply(ByVal items As IEnumerable(Of MovieIdList.Item))
        Dim added = items.Where(Function(f) f.State = MovieIdList.State.New).ToList
        DatabaseBackup.Create(_myvideosDBConn, MyVideosDBFile, DatabaseBackup.Reason.BeforeIds)
        Using transaction = _myvideosDBConn.BeginTransaction()
            Using insert = _myvideosDBConn.CreateCommand(), movie = _myvideosDBConn.CreateCommand()
                insert.CommandText = "INSERT INTO uniqueid (media_id, media_type, value, type, isDefault) VALUES (@id,'movie',@value,@type,@default);"
                movie.CommandText = "UPDATE movie SET Imdb=@value WHERE idMovie=@id;"
                For Each item In added
                    Dim hasIMDb = Not String.IsNullOrEmpty(item.IMDbId)
                    insert.Parameters.AddWithValue("@id", item.ID)
                    If hasIMDb Then
                        insert.Parameters.AddWithValue("@value", item.IMDbId)
                        insert.Parameters.AddWithValue("@type", "imdb")
                        insert.Parameters.AddWithValue("@default", True)
                        insert.ExecuteNonQuery()
                        movie.Parameters.AddWithValue("@id", item.ID)
                        movie.Parameters.AddWithValue("@value", item.IMDbId)
                        movie.ExecuteNonQuery()
                    End If
                    If item.TMDbId <> -1 Then
                        insert.Parameters.AddWithValue("@value", item.TMDbId.ToString(CultureInfo.InvariantCulture))
                        insert.Parameters.AddWithValue("@type", "tmdb")
                        insert.Parameters.AddWithValue("@default", Not hasIMDb)
                        insert.ExecuteNonQuery()
                    End If
                Next
            End Using
            transaction.Commit()
        End Using
        logger.Info(String.Format("[MovieIdList] {0} movies have got their ID", added.Count))
    End Sub

End Class
