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
Imports System.IO.Compression
Imports System.Net.Http
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Xml.Linq
Imports NLog

''' <summary>
''' Reads the ratings file that IMDb offers for personal and non-commercial use (https://developer.imdb.com/non-commercial-datasets/)
''' </summary>
Public NotInheritable Class IMDbRatings

    Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()

    Public Const DownloadAddress As String = "https://datasets.imdbws.com/title.ratings.tsv.gz"
    Private Const FileName As String = "title.ratings.tsv.gz"
    Private Const Header As String = "tconst" & vbTab & "averageRating" & vbTab & "numVotes"
    Private Const MaximumSize As Long = 200 * 1024 * 1024
    Private Shared ReadOnly StallTimeout As TimeSpan = TimeSpan.FromSeconds(30)

    Public Structure Rating
        Public Value As Double
        Public Votes As Integer
    End Structure

    Private Sub New()
    End Sub

    ''' <summary>
    ''' Returns the ratings file of the last 24 hours and downloads it if there is none. IMDb renews it once a day.
    ''' </summary>
    Public Shared Async Function GetFileAsync(ByVal client As HttpClient, ByVal folder As String, ByVal progress As IProgress(Of Integer), ByVal token As CancellationToken) As Task(Of String)
        Dim target = Path.Combine(folder, FileName)
        Dim age = Date.UtcNow - File.GetLastWriteTimeUtc(target)
        If File.Exists(target) AndAlso age >= TimeSpan.Zero AndAlso age < TimeSpan.FromHours(24) Then Return target

        Directory.CreateDirectory(folder)
        Dim partial_ = target & ".part"
        Try
            Using stall = CancellationTokenSource.CreateLinkedTokenSource(token)
                stall.CancelAfter(StallTimeout)
                Try
                    Using response = Await client.GetAsync(DownloadAddress, HttpCompletionOption.ResponseHeadersRead, stall.Token).ConfigureAwait(False)
                        response.EnsureSuccessStatusCode()
                        Dim expected = response.Content.Headers.ContentLength
                        Dim received As Long = 0
                        Using source = Await response.Content.ReadAsStreamAsync().ConfigureAwait(False), output = File.Create(partial_)
                            'closing the source ends a read that no longer gets any data
                            Using stall.Token.Register(Sub() source.Dispose())
                                Dim buffer(81919) As Byte
                                Do
                                    Dim count = Await source.ReadAsync(buffer, 0, buffer.Length, stall.Token).ConfigureAwait(False)
                                    If count = 0 Then Exit Do
                                    stall.CancelAfter(StallTimeout)
                                    received += count
                                    If received > MaximumSize Then Throw New InvalidDataException("The ratings file is too large.")
                                    output.Write(buffer, 0, count)
                                    If expected.GetValueOrDefault > 0 Then progress?.Report(CInt(Math.Min(100, received * 100 \ expected.Value)))
                                Loop
                            End Using
                        End Using
                        If expected.HasValue AndAlso expected.Value <> received Then Throw New InvalidDataException("The ratings file is not complete.")
                    End Using
                Catch ex As Exception When stall.IsCancellationRequested
                    token.ThrowIfCancellationRequested()
                    Throw New TimeoutException("IMDb did not answer in time.", ex)
                End Try
            End Using
            File.Delete(target)
            File.Move(partial_, target)
            logger.Info("[IMDbRatings] The ratings file has been downloaded")
            Return target
        Finally
            Try
                File.Delete(partial_)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                logger.Warn(String.Format("[IMDbRatings] {0}", ex.Message))
            End Try
        End Try
    End Function

    ''' <summary>
    ''' Reads the ratings of the wanted IDs only, the file holds more than a million
    ''' </summary>
    ''' <exception cref="InvalidDataException">The file is damaged or has another format. It has been removed, so that the next try downloads it again.</exception>
    Public Shared Function Read(ByVal path As String, ByVal wanted As HashSet(Of String), ByVal token As CancellationToken) As Dictionary(Of String, Rating)
        Dim found As New Dictionary(Of String, Rating)(StringComparer.Ordinal)
        Try
            Using reader As New StreamReader(New GZipStream(File.OpenRead(path), CompressionMode.Decompress))
                If reader.ReadLine() <> Header Then Throw New InvalidDataException("The ratings file has an unknown format.")
                Dim lines = 0
                Dim line = reader.ReadLine()
                While line IsNot Nothing
                    lines += 1
                    If lines Mod 50000 = 0 Then token.ThrowIfCancellationRequested()
                    Dim first = line.IndexOf(vbTab(0))
                    If first > 0 AndAlso wanted.Contains(line.Substring(0, first)) Then
                        Dim parts = line.Split(vbTab(0))
                        Dim rating As Rating
                        If parts.Length = 3 AndAlso Double.TryParse(parts(1), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, rating.Value) AndAlso
                            Integer.TryParse(parts(2), NumberStyles.None, CultureInfo.InvariantCulture, rating.Votes) AndAlso
                            rating.Value >= 1 AndAlso rating.Value <= 10 AndAlso rating.Votes > 0 Then found(parts(0)) = rating
                    End If
                    line = reader.ReadLine()
                End While
                If lines = 0 Then Throw New InvalidDataException("The ratings file is empty.")
            End Using
        Catch ex As InvalidDataException
            File.Delete(path)
            Throw
        End Try
        Return found
    End Function

    ''' <summary>
    ''' Returns the ID the way IMDb writes it, or nothing if it is none. Some old NFOs hold the number only.
    ''' </summary>
    Public Shared Function CleanId(ByVal id As String) As String
        Dim number = If(id, String.Empty).Trim
        If number.StartsWith("tt", StringComparison.OrdinalIgnoreCase) Then number = number.Substring(2)
        If number.Length = 0 OrElse number.Length > 12 OrElse Not number.All(Function(c) c >= "0"c AndAlso c <= "9"c) Then Return Nothing
        number = number.TrimStart("0"c)
        Return If(number.Length = 0, Nothing, "tt" & number.PadLeft(7, "0"c))
    End Function

End Class

''' <summary>
''' What the ratings file would change in the library
''' </summary>
Public Class IMDbRatingsComparison

    Public Class Item
        Public Property ID As Long
        Public Property ContentType As Enums.ContentType
        Public Property Locked As Boolean
        Public Property IsNew As Boolean
        Public Property Value As Double
        Public Property Votes As Integer
    End Class

    Public Class Summary
        Public Property Total As Integer
        Public Property Current As Integer
        Public Property NoRating As Integer
        Public Property NoID As Integer
    End Class

    Public ReadOnly Property Changes As New List(Of Item)
    Public ReadOnly Property Summaries As New Dictionary(Of Enums.ContentType, Summary)

    Public Function GetChanges(ByVal includeLocked As Boolean) As List(Of Item)
        Return Changes.Where(Function(f) includeLocked OrElse Not f.Locked).ToList
    End Function

End Class

''' <summary>
''' Writes the ratings of the database to NFO files that exist already. Everything else in these files stays as it is.
''' </summary>
Public NotInheritable Class RatingsNfo

    Public Enum Result
        Written
        NoNfo
        NotReachable
        Failed
    End Enum

    Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()
    Private Shared ReadOnly RatingTags As String() = {"rating", "votes", "ratings"}

    Private Sub New()
    End Sub

    ''' <param name="withSync">True to send the item to other programs, like Kodi, as well</param>
    ''' <param name="name">Name of the item, for messages</param>
    Public Shared Function Write(ByVal item As IMDbRatingsComparison.Item, ByVal withSync As Boolean, ByRef name As String) As Result
        Dim dbElement As Database.DBElement
        Dim sync As Enums.ModuleEventType
        Dim nfoPaths As List(Of String)
        Dim details As Object
        Dim rootName As String
        Dim isWanted As Func(Of XElement, Boolean) = Function(f) True
        Select Case item.ContentType
            Case Enums.ContentType.Movie
                dbElement = Master.DB.Load_Movie(item.ID)
                name = dbElement.Movie.Title
                details = dbElement.Movie
                rootName = "movie"
                sync = Enums.ModuleEventType.Sync_Movie
                nfoPaths = FileUtils.GetFilenameList.Movie(dbElement, Enums.ModifierType.MainNFO)
            Case Enums.ContentType.TVShow
                dbElement = Master.DB.Load_TVShow(item.ID, False, False)
                name = dbElement.TVShow.Title
                details = dbElement.TVShow
                rootName = "tvshow"
                sync = Enums.ModuleEventType.Sync_TVShow
                nfoPaths = FileUtils.GetFilenameList.TVShow(dbElement, Enums.ModifierType.MainNFO)
            Case Enums.ContentType.TVEpisode
                dbElement = Master.DB.Load_TVEpisode(item.ID, True)
                Dim episode = dbElement.TVEpisode
                name = If(dbElement.FilenameSpecified, Path.GetFileName(dbElement.Filename), episode.Title)
                details = episode
                rootName = "episodedetails"
                sync = Enums.ModuleEventType.Sync_TVEpisode
                nfoPaths = FileUtils.GetFilenameList.TVEpisode(dbElement, Enums.ModifierType.EpisodeNFO)
                nfoPaths.Add(NfoExtras.GetEpisodeNfoPath(dbElement.Filename, episode.Season, episode.Episode))
                'a file can hold several episodes
                isWanted = Function(f) f.Element("season")?.Value.Trim = episode.Season.ToString(CultureInfo.InvariantCulture) AndAlso
                    f.Element("episode")?.Value.Trim = episode.Episode.ToString(CultureInfo.InvariantCulture)
            Case Else
                Throw New ArgumentException("item")
        End Select
        If Not dbElement.IsOnline Then Return Result.NotReachable
        nfoPaths = nfoPaths.Distinct(StringComparer.OrdinalIgnoreCase).Where(Function(f) File.Exists(f)).ToList
        If nfoPaths.Count = 0 Then Return Result.NoNfo

        Dim ratings = GetRatingElements(details)
        For Each nfoPath In nfoPaths
            Try
                ReplaceInFile(nfoPath, rootName, isWanted, ratings)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is Xml.XmlException OrElse
                TypeOf ex Is InvalidDataException OrElse TypeOf ex Is Text.DecoderFallbackException
                logger.Error(ex, String.Format("[IMDbRatings] The ratings could not be written to ""{0}""", nfoPath))
                Return Result.Failed
            End Try
        Next
        If withSync Then ModulesManager.Instance.RunGeneric(sync, Nothing, Nothing, False, dbElement)
        Return Result.Written
    End Function

    ''' <summary>
    ''' The ratings in the form in which Ember writes them to a new NFO
    ''' </summary>
    Private Shared Function GetRatingElements(ByVal details As Object) As List(Of XElement)
        Dim document As New XDocument
        Using writer = document.CreateWriter
            Dim serializer As New Xml.Serialization.XmlSerializer(details.GetType)
            serializer.Serialize(writer, details)
        End Using
        Return RatingTags.Select(Function(f) document.Root.Element(f)).Where(Function(f) f IsNot Nothing).ToList
    End Function

    Private Shared Sub ReplaceInFile(ByVal nfoPath As String, ByVal rootName As String, ByVal isWanted As Func(Of XElement, Boolean), ByVal ratings As List(Of XElement))
        Dim bytes = File.ReadAllBytes(nfoPath)
        Dim hasMark = bytes.Take(3).SequenceEqual(New Byte() {&HEF, &HBB, &HBF})
        Dim utf8 As New Text.UTF8Encoding(hasMark, True)
        Dim text = utf8.GetString(bytes, If(hasMark, 3, 0), bytes.Length - If(hasMark, 3, 0))
        Dim changed = Replace(text, rootName, isWanted, ratings)
        If changed = text Then Return

        Dim attributes = File.GetAttributes(nfoPath)
        If attributes.HasFlag(FileAttributes.ReadOnly) Then Throw New UnauthorizedAccessException("The file is read-only.")
        'hidden files cannot be overwritten
        If attributes.HasFlag(FileAttributes.Hidden) Then File.SetAttributes(nfoPath, FileAttributes.Normal)
        File.WriteAllText(nfoPath, changed, utf8)
        If attributes.HasFlag(FileAttributes.Hidden) Then File.SetAttributes(nfoPath, attributes)
    End Sub

    ''' <exception cref="InvalidDataException">The ratings cannot be replaced without changing something else</exception>
    Friend Shared Function Replace(ByVal text As String, ByVal rootName As String, ByVal isWanted As Func(Of XElement, Boolean), ByVal ratings As List(Of XElement)) As String
        Dim found = False
        Dim result = Regex.Replace(text, String.Format("<{0}(\s[^>]*)?>.*?</{0}\s*>", rootName),
                                   Function(match)
                                       Dim before = XElement.Parse(match.Value, LoadOptions.PreserveWhitespace)
                                       If Not isWanted(before) Then Return match.Value
                                       found = True
                                       Dim block = ReplaceInBlock(match.Value, rootName, ratings)
                                       'nothing but the ratings may be different
                                       If Not XNode.DeepEquals(WithoutRatings(before), WithoutRatings(XElement.Parse(block, LoadOptions.PreserveWhitespace))) Then
                                           Throw New InvalidDataException("The ratings of this file could not be replaced without changing something else.")
                                       End If
                                       Return block
                                   End Function, RegexOptions.Singleline)
        If Not found Then Throw New InvalidDataException(String.Format("The file has no matching <{0}>.", rootName))
        Return result
    End Function

    Private Shared Function ReplaceInBlock(ByVal block As String, ByVal rootName As String, ByVal ratings As List(Of XElement)) As String
        Dim newLine = If(block.Contains(vbCrLf), vbCrLf, vbLf)
        Dim root = XElement.Parse(block, LoadOptions.PreserveWhitespace Or LoadOptions.SetLineInfo)
        Dim lineStarts As New List(Of Integer) From {0}
        For i = 0 To block.Length - 1
            If block(i) = vbLf OrElse (block(i) = vbCr AndAlso (i = block.Length - 1 OrElse block(i + 1) <> vbLf)) Then lineStarts.Add(i + 1)
        Next

        Dim edits As New List(Of Tuple(Of Integer, Integer, String))
        Dim added = String.Empty
        For Each rating In ratings
            Dim name = rating.Name.LocalName
            Dim replacement = Regex.Replace(If(name = "ratings", WithOtherRatings(rating, root), rating).ToString, "\r?\n", String.Concat(newLine, "  "))
            Dim existing = root.Elements(name).ToList
            If existing.Count = 0 Then added = String.Concat(added, "  ", replacement, newLine)
            For Each element In existing
                Dim info = DirectCast(element, Xml.IXmlLineInfo)
                'the position is that of the name, one character after the bracket
                Dim start = lineStarts(info.LineNumber - 1) + info.LinePosition - 2
                Dim tag = Regex.Match(block.Substring(start), String.Format("^<{0}(?:\s[^>]*)?(?:/>|>.*?</{0}\s*>)", name), RegexOptions.Singleline)
                If Not tag.Success Then Throw New InvalidDataException(String.Format("<{0}> could not be found.", name))
                edits.Add(Tuple.Create(start, tag.Length, If(element Is existing(0), replacement, String.Empty)))
            Next
        Next
        If added.Length > 0 Then edits.Add(Tuple.Create(block.LastIndexOf(String.Concat("</", rootName), StringComparison.Ordinal), 0, added))
        For Each edit In edits.OrderByDescending(Function(f) f.Item1)
            block = String.Concat(block.Substring(0, edit.Item1), edit.Item3, block.Substring(edit.Item1 + edit.Item2))
        Next
        Return block
    End Function

    ''' <summary>
    ''' Adds the ratings of other websites that are only in the file. "default" is an old rating without a source.
    ''' </summary>
    Private Shared Function WithOtherRatings(ByVal ratings As XElement, ByVal root As XElement) As XElement
        Dim result As New XElement(ratings)
        For Each other In root.Elements("ratings").Elements("rating")
            Dim type = other.Attribute("name")?.Value
            If String.IsNullOrEmpty(type) OrElse type = "default" OrElse result.Elements("rating").Any(Function(f) f.Attribute("name")?.Value = type) Then Continue For
            Dim copy = XElement.Parse(other.ToString)
            copy.SetAttributeValue("default", "false")
            result.Add(copy)
        Next
        Return result
    End Function

    Private Shared Function WithoutRatings(ByVal root As XElement) As XElement
        Dim copy As New XElement(root)
        copy.Elements.Where(Function(f) RatingTags.Contains(f.Name.LocalName)).Remove()
        'spaces and line breaks between the tags do not matter
        copy.Nodes.OfType(Of XText).Where(Function(f) String.IsNullOrWhiteSpace(f.Value)).ToList.ForEach(Sub(f) f.Remove())
        Return copy
    End Function

End Class

Partial Public Class Database

    Private Shared ReadOnly IMDbRatingTables As New Dictionary(Of Enums.ContentType, String()) From {
        {Enums.ContentType.Movie, {"movie", "idMovie", String.Empty}},
        {Enums.ContentType.TVShow, {"tvshow", "idShow", String.Empty}},
        {Enums.ContentType.TVEpisode, {"episode", "idEpisode", " WHERE m.idFile<>-1"}}}

    ''' <summary>
    ''' Compares the library with the ratings file, nothing is changed
    ''' </summary>
    Public Function IMDbRatings_Compare(ByVal path As String, ByVal token As Threading.CancellationToken) As IMDbRatingsComparison
        Dim result As New IMDbRatingsComparison
        Dim candidates As New List(Of Tuple(Of IMDbRatingsComparison.Item, String))
        For Each table In IMDbRatingTables
            Dim summary As New IMDbRatingsComparison.Summary
            result.Summaries.Add(table.Key, summary)
            Dim mediaType = Convert_ContentTypeToMediaType(table.Key)
            Using command = _myvideosDBConn.CreateCommand()
                command.CommandText = String.Format(
                    "SELECT m.{1} AS id, m.Lock AS isLocked, u.value AS imdb, r.rating AS rating, r.votes AS votes FROM {0} m " &
                    "LEFT JOIN uniqueid u ON u.media_id=m.{1} AND u.media_type='{2}' AND u.type='imdb' " &
                    "LEFT JOIN rating r ON r.media_id=m.{1} AND r.media_type='{2}' AND r.rating_type='imdb'{3} GROUP BY m.{1};",
                    table.Value(0), table.Value(1), mediaType, table.Value(2))
                Using reader = command.ExecuteReader()
                    While reader.Read
                        summary.Total += 1
                        Dim id = IMDbRatings.CleanId(reader("imdb").ToString)
                        If id Is Nothing Then
                            summary.NoID += 1
                        Else
                            Dim isNew = DBNull.Value.Equals(reader("rating"))
                            candidates.Add(Tuple.Create(New IMDbRatingsComparison.Item With {
                                                        .ID = CLng(reader("id")), .ContentType = table.Key, .IsNew = isNew,
                                                        .Locked = Not DBNull.Value.Equals(reader("isLocked")) AndAlso CBool(reader("isLocked")),
                                                        .Value = If(isNew, 0, CDbl(reader("rating"))),
                                                        .Votes = If(DBNull.Value.Equals(reader("votes")), 0, CInt(reader("votes")))}, id))
                        End If
                    End While
                End Using
            End Using
        Next

        Dim ratings = IMDbRatings.Read(path, New HashSet(Of String)(candidates.Select(Function(f) f.Item2)), token)
        For Each candidate In candidates
            Dim item = candidate.Item1
            Dim rating As IMDbRatings.Rating
            If Not ratings.TryGetValue(candidate.Item2, rating) Then
                result.Summaries(item.ContentType).NoRating += 1
            ElseIf Not item.IsNew AndAlso item.Value = rating.Value AndAlso item.Votes = rating.Votes Then
                result.Summaries(item.ContentType).Current += 1
            Else
                item.Value = rating.Value
                item.Votes = rating.Votes
                result.Changes.Add(item)
            End If
        Next
        Return result
    End Function

    ''' <summary>
    ''' Stores the ratings in the database, all or none. NFO files are not changed.
    ''' </summary>
    ''' <exception cref="DatabaseBackupException">There is no backup, so nothing has been changed.</exception>
    Public Sub IMDbRatings_Apply(ByVal changes As IEnumerable(Of IMDbRatingsComparison.Item))
        DatabaseBackup.Create(_myvideosDBConn, MyVideosDBFile, DatabaseBackup.Reason.BeforeRatings)
        Dim count = 0
        Using transaction = _myvideosDBConn.BeginTransaction()
            For Each group In changes.GroupBy(Function(f) f.ContentType)
                Dim table = IMDbRatingTables(group.Key)
                Dim preferred = If(group.Key = Enums.ContentType.Movie, Master.eSettings.MovieScraperRatingDefaultType, Master.eSettings.TVScraperRatingDefaultType) = "imdb"
                Dim item = String.Format("media_id=@id AND media_type='{0}'", Convert_ContentTypeToMediaType(group.Key))
                Using update = _myvideosDBConn.CreateCommand(), insert = _myvideosDBConn.CreateCommand(),
                    isShown = _myvideosDBConn.CreateCommand(), show = _myvideosDBConn.CreateCommand()
                    update.CommandText = String.Format("UPDATE rating SET rating=@rating, votes=@votes, rating_max=10 WHERE {0} AND rating_type='imdb';", item)
                    insert.CommandText = String.Format("INSERT INTO rating (media_id, media_type, rating_type, rating_max, rating, votes, isDefault) VALUES (@id,'{0}','imdb',10,@rating,@votes,0);",
                                                       Convert_ContentTypeToMediaType(group.Key))
                    'a rating of another website that is shown on purpose stays the shown one
                    isShown.CommandText = String.Format("SELECT COALESCE(SUM(isDefault<>0 AND rating_type NOT IN ('imdb','default')),0)=0 AND (@preferred OR SUM(isDefault<>0 AND rating_type='imdb')>0) FROM rating WHERE {0};", item)
                    '"default" is an old rating without a source
                    show.CommandText = String.Format("UPDATE rating SET isDefault=(rating_type='imdb') WHERE {0}; UPDATE {1} SET Rating=@text, Votes=@textvotes WHERE {2}=@id;", item, table(0), table(1))
                    isShown.Parameters.AddWithValue("@preferred", preferred)
                    For Each change In group
                        For Each command As SQLiteCommand In {update, insert}
                            command.Parameters.AddWithValue("@id", change.ID)
                            command.Parameters.AddWithValue("@rating", change.Value)
                            command.Parameters.AddWithValue("@votes", change.Votes)
                        Next
                        If update.ExecuteNonQuery() = 0 Then insert.ExecuteNonQuery()
                        isShown.Parameters.AddWithValue("@id", change.ID)
                        If CLng(isShown.ExecuteScalar()) <> 0 Then
                            show.Parameters.AddWithValue("@id", change.ID)
                            show.Parameters.AddWithValue("@text", New MediaContainers.RatingDetails With {.Max = 10, .Value = change.Value}.ValueNormalized.ToString)
                            show.Parameters.AddWithValue("@textvotes", change.Votes.ToString)
                            show.ExecuteNonQuery()
                        End If
                        count += 1
                    Next
                End Using
            Next
            transaction.Commit()
        End Using
        logger.Info(String.Format("[IMDbRatings] {0} ratings have been updated", count))
    End Sub

End Class
