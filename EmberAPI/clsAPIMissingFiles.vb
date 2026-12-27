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
Imports System.IO
Imports System.Linq
Imports System.Threading.Tasks

Partial Public Class Database

    ''' <summary>
    ''' An entry of the database whose video file is gone
    ''' </summary>
    Public Class MissingFile

        Public Property ContentType As Enums.ContentType
        Public Property ID As Long
        ''' <summary>
        ''' Only for episodes
        ''' </summary>
        Public Property ShowID As Long = -1
        Public Property FilePath As String
        Public Property SourcePath As String

    End Class

    ''' <summary>
    ''' Looks for movies and episodes whose file was renamed, moved or deleted. Entries of a source that can not be reached are left out.
    ''' </summary>
    ''' <param name="sourceIDs">Only these sources. If empty, all sources that take part in library updates.</param>
    ''' <param name="unreadable">Folders that could not be read, their entries are left out</param>
    Public Function Get_MissingFiles(ByVal movies As Boolean, ByVal episodes As Boolean, ByVal sourceIDs As List(Of Long), ByVal unreadable As IEnumerable(Of String)) As List(Of MissingFile)
        Dim entries As New List(Of MissingFile)
        Dim filter As String = If(sourceIDs IsNot Nothing AndAlso sourceIDs.Count > 0, String.Format("S.idSource IN ({0})", String.Join(",", sourceIDs)), "S.bExclude = 0")
        If movies Then Read_FileEntries(entries, Enums.ContentType.Movie, String.Concat("SELECT M.idMovie, -1, M.MoviePath, S.strPath FROM movie AS M INNER JOIN moviesource AS S ON (M.idSource = S.idSource) WHERE ", filter, ";"))
        If episodes Then Read_FileEntries(entries, Enums.ContentType.TVEpisode, String.Concat("SELECT E.idEpisode, E.idShow, F.strFilename, S.strPath FROM episode AS E INNER JOIN files AS F ON (E.idFile = F.idFile) INNER JOIN tvshowsource AS S ON (E.idSource = S.idSource) WHERE ", filter, ";"))

        'one look at each folder instead of one at each file, a library on a network drive has thousands of files
        Dim folders = entries.GroupBy(Function(f) Path.GetDirectoryName(f.FilePath), StringComparer.OrdinalIgnoreCase).ToList
        Dim candidates As New Concurrent.ConcurrentBag(Of MissingFile)
        Parallel.ForEach(folders, New ParallelOptions With {.MaxDegreeOfParallelism = 4},
                         Sub(folder)
                             Dim names As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                             Try
                                 names.UnionWith(Directory.EnumerateFiles(folder.Key).Select(Function(f) Path.GetFileName(f)))
                             Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                                 'each file is checked below
                             End Try
                             For Each entry In folder.Where(Function(f) Not names.Contains(Path.GetFileName(f.FilePath)))
                                 candidates.Add(entry)
                             Next
                         End Sub)

        Dim unavailable As New SourceAvailability
        Return candidates.Where(Function(f) Not unreadable.Any(Function(u) Is_InFolder(f.FilePath, u)) AndAlso Is_Gone(f, unavailable)).
            OrderBy(Function(f) f.FilePath, StringComparer.OrdinalIgnoreCase).ToList
    End Function

    ''' <summary>
    ''' Removes these entries from the database, unless their file is back. No file is deleted.
    ''' </summary>
    ''' <returns>Source folders that could not be reached. Nothing that belongs to them has been removed.</returns>
    ''' <exception cref="DatabaseBackupException">The database could not be copied before. Nothing has been removed.</exception>
    Public Function Delete_MissingFiles(ByVal entries As IEnumerable(Of MissingFile)) As List(Of String)
        Dim unavailable As New SourceAvailability
        DatabaseBackup.Create(_myvideosDBConn, MyVideosDBFile, DatabaseBackup.Reason.BeforeClean)

        Using transaction As SQLiteTransaction = _myvideosDBConn.BeginTransaction()
            Dim gone = entries.Where(Function(f) Is_Gone(f, unavailable)).ToList
            For Each entry In gone
                logger.Info(String.Format("[Database] [Delete_MissingFiles] {0}", entry.FilePath))
                If entry.ContentType = Enums.ContentType.Movie Then
                    Delete_Movie(entry.ID, True)
                Else
                    Delete_TVEpisode(entry.ID, False, False, True)
                End If
            Next
            'like Clean, a show without any video is not kept
            For Each showID In gone.Where(Function(f) f.ContentType = Enums.ContentType.TVEpisode).Select(Function(f) f.ShowID).Distinct
                Dim videos As Long
                Using command As SQLiteCommand = _myvideosDBConn.CreateCommand()
                    command.CommandText = String.Format("SELECT COUNT(*) FROM episode WHERE idShow = {0} AND NOT idFile = -1;", showID)
                    videos = Convert.ToInt64(command.ExecuteScalar())
                End Using
                If videos = 0 Then Delete_TVShow(showID, True)
            Next
            transaction.Commit()
        End Using
        Return unavailable.Paths
    End Function

    Private Sub Read_FileEntries(ByVal entries As List(Of MissingFile), ByVal contentType As Enums.ContentType, ByVal query As String)
        Using command As SQLiteCommand = _myvideosDBConn.CreateCommand()
            command.CommandText = query
            Using reader As SQLiteDataReader = command.ExecuteReader()
                While reader.Read
                    If String.IsNullOrEmpty(reader(2).ToString) Then Continue While
                    entries.Add(New MissingFile With {
                                .ContentType = contentType,
                                .ID = Convert.ToInt64(reader(0)),
                                .ShowID = Convert.ToInt64(reader(1)),
                                .FilePath = reader(2).ToString,
                                .SourcePath = reader(3).ToString})
                End While
            End Using
        End Using
    End Sub

    Private Shared Function Is_Gone(ByVal entry As MissingFile, ByVal unavailable As SourceAvailability) As Boolean
        Dim isMissing = unavailable.IsMissing(entry.FilePath, entry.SourcePath)
        Return isMissing.HasValue AndAlso isMissing.Value
    End Function

    Private Shared Function Is_InFolder(ByVal filePath As String, ByVal folder As String) As Boolean
        Return filePath.StartsWith(String.Concat(folder.TrimEnd(Path.DirectorySeparatorChar), Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase)
    End Function

End Class
