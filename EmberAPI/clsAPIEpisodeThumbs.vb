Imports System.Data
Imports System.IO
Imports System.Text.RegularExpressions
Imports NLog

''' <summary>
''' Thumbnails of files with several episodes. Kodi 22 reads "name-S01E02-thumb.jpg" for each episode of such a file and ignores
''' "name-thumb.jpg", which older versions use for all of them. Both are saved, the shared one shows the first episode.
''' </summary>
Public NotInheritable Class EpisodeThumbs

    Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()

    Private Sub New()
    End Sub

    Public Shared Function GetPath(ByVal videoPath As String, ByVal season As Integer, ByVal episode As Integer) As String
        If Not Master.eSettings.TVUseFrodo OrElse Not Master.eSettings.TVEpisodePosterFrodo Then Return String.Empty
        If String.IsNullOrEmpty(videoPath) OrElse season < 0 OrElse episode < 0 Then Return String.Empty
        Return String.Format("{0}-S{1:00}E{2:00}-thumb.jpg", FileUtils.Common.RemoveExtFromPath(videoPath), season, episode)
    End Function

    ''' <summary>
    ''' The existing thumbnails of single episodes that belong to this video file
    ''' </summary>
    Public Shared Function GetFiles(ByVal videoPath As String) As List(Of String)
        Try
            Dim basePath = FileUtils.Common.RemoveExtFromPath(videoPath)
            Dim folder = Path.GetDirectoryName(basePath)
            If Not Directory.Exists(folder) Then Return New List(Of String)
            Dim pattern = String.Concat("^", Regex.Escape(Path.GetFileName(basePath)), "-S\d{2,}E\d{2,}-thumb\.jpg$")
            Return Directory.EnumerateFiles(folder, "*-thumb.jpg").Where(Function(f) Regex.IsMatch(Path.GetFileName(f), pattern, RegexOptions.IgnoreCase)).ToList
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException
            logger.Warn("[Artwork] The episode thumbnails of ""{0}"" could not be listed: {1}", videoPath, ex.Message)
            Return New List(Of String)
        End Try
    End Function

    ''' <summary>
    ''' True if the episode only has the thumbnail of the whole file, which can show another episode
    ''' </summary>
    Public Shared Function UsesSharedFile(ByVal dbElement As Database.DBElement) As Boolean
        Dim current = dbElement.ImagesContainer.Poster.LocalFilePath
        Return Not String.IsNullOrEmpty(current) AndAlso IsIn(GetShared(dbElement), current) AndAlso Not String.IsNullOrEmpty(GetOwn(dbElement, False))
    End Function

    ''' <summary>
    ''' The files to write for the selected thumbnail. The one that belongs to the episode is the last.
    ''' </summary>
    Friend Shared Function GetDestinations(ByVal dbElement As Database.DBElement) As List(Of String)
        Dim files = GetShared(dbElement)
        Dim isFirst As Boolean
        Dim own = GetOwn(dbElement, isFirst)
        If String.IsNullOrEmpty(own) Then Return files

        'the shared thumbnail is not copied for the episode, nobody knows which episode it shows
        Dim isShared = IsIn(files, dbElement.ImagesContainer.Poster.LocalFilePath)
        If Not isFirst Then files = files.Where(Function(f) Not File.Exists(f)).ToList
        If Not isShared Then files.Add(own)
        Return files
    End Function

    ''' <summary>
    ''' The files to remove if the episode has no thumbnail any more. The shared one stays if it belongs to another episode.
    ''' </summary>
    Friend Shared Function GetObsoleteFiles(ByVal dbElement As Database.DBElement) As List(Of String)
        Dim files = GetShared(dbElement)
        Dim isFirst As Boolean
        Dim own = GetOwn(dbElement, isFirst)
        If String.IsNullOrEmpty(own) Then Return files
        If Not isFirst AndAlso Not IsIn(files, Master.DB.Get_ArtForItem(dbElement.ID, "episode", "thumb")) Then files.Clear()
        files.Add(own)
        Return files
    End Function

    ''' <summary>
    ''' All files that can hold the thumbnail of the episode, its own one first
    ''' </summary>
    Friend Shared Function GetCandidates(ByVal dbElement As Database.DBElement) As List(Of String)
        Dim files = GetShared(dbElement)
        Dim own = GetOwn(dbElement, False)
        If Not String.IsNullOrEmpty(own) Then files.Insert(0, own)
        Return files
    End Function

    Private Shared Function GetShared(ByVal dbElement As Database.DBElement) As List(Of String)
        Return FileUtils.GetFilenameList.TVEpisode(dbElement, Enums.ModifierType.EpisodePoster)
    End Function

    ''' <returns>Empty if the file has only one episode</returns>
    Private Shared Function GetOwn(ByVal dbElement As Database.DBElement, ByRef isFirst As Boolean) As String
        isFirst = True
        Dim own = GetPath(dbElement.Filename, dbElement.TVEpisode.Season, dbElement.TVEpisode.Episode)
        If String.IsNullOrEmpty(own) Then Return String.Empty

        Dim hasOthers = dbElement.IsPartOfFile
        Using command As SQLite.SQLiteCommand = Master.DB.MyVideosDBConn.CreateCommand()
            command.CommandText = "SELECT Season, Episode FROM episode WHERE idEpisode <> (?) AND idFile IN (SELECT idFile FROM files WHERE strFilename = (?));"
            command.Parameters.Add("parID", DbType.Int64, 0, "idEpisode").Value = dbElement.ID
            command.Parameters.Add("parFilename", DbType.String, 0, "strFilename").Value = dbElement.Filename
            Using reader As SQLite.SQLiteDataReader = command.ExecuteReader()
                While reader.Read()
                    Dim season = Convert.ToInt32(reader("Season")), episode = Convert.ToInt32(reader("Episode"))
                    'the same episode twice is not another one, for example "Part 1" and "Part 2" as S01E01a and S01E01b
                    If season = dbElement.TVEpisode.Season AndAlso episode = dbElement.TVEpisode.Episode Then Continue While
                    hasOthers = True
                    If season < dbElement.TVEpisode.Season OrElse (season = dbElement.TVEpisode.Season AndAlso episode < dbElement.TVEpisode.Episode) Then isFirst = False
                End While
            End Using
        End Using
        Return If(hasOthers, own, String.Empty)
    End Function

    Private Shared Function IsIn(ByVal files As List(Of String), ByVal filePath As String) As Boolean
        Return Not String.IsNullOrEmpty(filePath) AndAlso files.Contains(filePath, StringComparer.OrdinalIgnoreCase)
    End Function

End Class
