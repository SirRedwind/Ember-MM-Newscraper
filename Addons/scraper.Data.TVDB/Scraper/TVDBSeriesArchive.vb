Imports System.IO
Imports System.IO.Compression
Imports System.Net.Http
Imports System.Threading
Imports System.Xml
Imports NLog
Imports TVDB.Interfaces
Imports TVDB.Model

Namespace TVDBs

    Friend NotInheritable Class TVDBSeriesArchive

        Private Shared ReadOnly Client As New HttpClient()
        Friend Shared ReadOnly DefaultTimeout As TimeSpan = TimeSpan.FromSeconds(8)
        Private Shared ReadOnly DefaultCacheLifetime As TimeSpan = TimeSpan.FromMinutes(5)
        Private Const MaxCachedArchives As Integer = 32
        Private Const MaxCacheBytes As Integer = 32 * 1024 * 1024
        ' Each add-on owns its cache. Keep ZIP bytes so callers always receive fresh model instances.
        Private Shared ReadOnly Cache As New Dictionary(Of String, (Bytes As Byte(), Expires As DateTime))(StringComparer.Ordinal)
        Private Shared CachedBytes As Integer

        Private _series As Series
        Friend ReadOnly Property Series As Series
            Get
                Return _series
            End Get
        End Property
        Friend ReadOnly Property Episodes As New List(Of Episode)
        Friend ReadOnly Property Actors As New List(Of Actor)
        Friend ReadOnly Property Banners As New List(Of Banner)
        Friend ReadOnly Property Language As String
        Private ReadOnly _seriesComplete As Boolean = True
        Private ReadOnly _actorsComplete As Boolean = True
        Private ReadOnly _bannersComplete As Boolean = True

        Private ReadOnly Property IsComplete As Boolean
            Get
                Return _seriesComplete AndAlso _actorsComplete AndAlso _bannersComplete
            End Get
        End Property

        Friend Shared Async Function Download(ByVal seriesId As Integer, ByVal language As String, ByVal apiKey As String,
                                              ByVal mirror As Mirror, ByVal logger As Logger, ByVal includeSeries As Boolean,
                                              ByVal includeActors As Boolean, ByVal includeBanners As Boolean,
                                              Optional cancellationToken As CancellationToken = Nothing,
                                              Optional requestTimeout As TimeSpan? = Nothing,
                                              Optional cacheLifetime As TimeSpan? = Nothing) As Task(Of TVDBSeriesArchive)
            cancellationToken.ThrowIfCancellationRequested()
            If seriesId <= 0 OrElse String.IsNullOrEmpty(language) OrElse mirror Is Nothing Then Return Nothing

            Dim url = String.Format("{0}/api/{1}/series/{2}/all/{3}.zip", mirror.Address, apiKey, seriesId, language)
            Using deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, CancellationToken.None)
                deadline.CancelAfter(If(requestTimeout, DefaultTimeout))
                Dim token = deadline.Token
                Dim cachedPartial As TVDBSeriesArchive = Nothing
                Try
                    Dim cachedBytes = ReadCache(url)
                    If cachedBytes IsNot Nothing Then
                        Dim archive = ReadArchive(cachedBytes, seriesId, language, logger, includeSeries, includeActors, includeBanners, token)
                        If archive.IsComplete Then
                            logger.Trace("TVDB archive cache hit for series {0}, language {1}.", seriesId, language)
                            Return archive
                        End If
                        cachedPartial = archive
                        SyncLock Cache
                            Dim current As (Bytes As Byte(), Expires As DateTime) = Nothing
                            If Cache.TryGetValue(url, current) AndAlso current.Bytes Is cachedBytes Then RemoveCachedArchive(url)
                        End SyncLock
                    End If
                    Using response = Await Client.GetAsync(url, HttpCompletionOption.ResponseContentRead, token).ConfigureAwait(False)
                        token.ThrowIfCancellationRequested()
                        If Not response.IsSuccessStatusCode Then
                            logger.Warn("TVDB archive request for series {0}, language {1}, returned HTTP {2}.", seriesId, language, CInt(response.StatusCode))
                            Return cachedPartial
                        End If

                        Dim bytes = Await response.Content.ReadAsByteArrayAsync().ConfigureAwait(False)
                        Dim archive = ReadArchive(bytes, seriesId, language, logger, includeSeries, includeActors, includeBanners, token)
                        If archive.IsComplete Then
                            StoreArchive(url, bytes, If(cacheLifetime, DefaultCacheLifetime))
                        ElseIf cachedPartial IsNot Nothing Then
                            archive.RecoverSections(cachedPartial)
                        End If
                        Return archive
                    End Using
                Catch ex As OperationCanceledException When Not cancellationToken.IsCancellationRequested
                    logger.Warn("TVDB archive request for series {0}, language {1}, exceeded its deadline.", seriesId, language)
                    Return cachedPartial
                Catch ex As HttpRequestException
                    cancellationToken.ThrowIfCancellationRequested()
                    logger.Warn("TVDB archive request for series {0}, language {1}, failed ({2}).", seriesId, language, ex.GetBaseException().GetType().Name)
                    Return cachedPartial
                Catch ex As InvalidDataException
                    cancellationToken.ThrowIfCancellationRequested()
                    logger.Warn("TVDB archive for series {0}, language {1}, is not a readable ZIP.", seriesId, language)
                    Return cachedPartial
                End Try
            End Using
        End Function

        Private Shared Function ReadArchive(bytes As Byte(), seriesId As Integer, language As String, logger As Logger,
                                            includeSeries As Boolean, includeActors As Boolean, includeBanners As Boolean,
                                            token As CancellationToken) As TVDBSeriesArchive
            token.ThrowIfCancellationRequested()
            Using stream As New MemoryStream(bytes, writable:=False), zip As New ZipArchive(stream, ZipArchiveMode.Read)
                Dim archive As New TVDBSeriesArchive(zip, seriesId, language, logger, includeSeries, includeActors, includeBanners, token)
                token.ThrowIfCancellationRequested()
                Return archive
            End Using
        End Function

        Private Shared Function ReadCache(url As String) As Byte()
            SyncLock Cache
                Dim entry As (Bytes As Byte(), Expires As DateTime) = Nothing
                If Cache.TryGetValue(url, entry) Then
                    If entry.Expires > DateTime.UtcNow Then Return entry.Bytes
                    RemoveCachedArchive(url)
                End If
            End SyncLock
            Return Nothing
        End Function

        Private Shared Sub StoreArchive(url As String, bytes As Byte(), lifetime As TimeSpan)
            If bytes.Length > MaxCacheBytes OrElse lifetime <= TimeSpan.Zero Then Return
            SyncLock Cache
                Dim now = DateTime.UtcNow
                For Each expired In Cache.Where(Function(entry) entry.Value.Expires <= now).Select(Function(entry) entry.Key).ToArray()
                    RemoveCachedArchive(expired)
                Next
                If Cache.ContainsKey(url) Then RemoveCachedArchive(url)
                While Cache.Count >= MaxCachedArchives OrElse CachedBytes + bytes.Length > MaxCacheBytes
                    RemoveCachedArchive(Cache.OrderBy(Function(entry) entry.Value.Expires).First().Key)
                End While
                Cache.Add(url, (bytes, now.Add(lifetime)))
                CachedBytes += bytes.Length
            End SyncLock
        End Sub

        Private Shared Sub RemoveCachedArchive(url As String)
            CachedBytes -= Cache(url).Bytes.Length
            Cache.Remove(url)
        End Sub

        Private Sub RecoverSections(previous As TVDBSeriesArchive)
            ' The refresh can repair one section and lose another. Return available data without caching the partial ZIP.
            If Not _seriesComplete AndAlso previous._seriesComplete Then
                _series = previous.Series
                Episodes.Clear()
                Episodes.AddRange(previous.Episodes)
            End If
            If Not _actorsComplete AndAlso previous._actorsComplete Then
                Actors.Clear()
                Actors.AddRange(previous.Actors)
            End If
            If Not _bannersComplete AndAlso previous._bannersComplete Then
                Banners.Clear()
                Banners.AddRange(previous.Banners)
            End If
        End Sub

        Private Sub New(ByVal zip As ZipArchive, ByVal seriesId As Integer, ByVal language As String, ByVal logger As Logger,
                        ByVal includeSeries As Boolean, ByVal includeActors As Boolean, ByVal includeBanners As Boolean, token As CancellationToken)
            Me.Language = language
            If includeSeries Then
                Dim complete = True
                Dim data = ReadRoot(zip, language & ".xml", "Data", seriesId, logger, token)
                _series = ReadRecords(Of Series)(data, "Series", seriesId, logger, token, complete).FirstOrDefault()
                Episodes.AddRange(ReadRecords(Of Episode)(data, "Episode", seriesId, logger, token, complete))
                _seriesComplete = complete AndAlso _series IsNot Nothing
            End If
            If includeActors Then
                Dim complete = True
                Actors.AddRange(ReadRecords(Of Actor)(ReadRoot(zip, "actors.xml", "Actors", seriesId, logger, token), "Actor", seriesId, logger, token, complete))
                _actorsComplete = complete
            End If
            If includeBanners Then
                Dim complete = True
                Banners.AddRange(ReadRecords(Of Banner)(ReadRoot(zip, "banners.xml", "Banners", seriesId, logger, token), "Banner", seriesId, logger, token, complete))
                _bannersComplete = complete
            End If
        End Sub

        Private Shared Function ReadRoot(ByVal zip As ZipArchive, ByVal fileName As String, ByVal rootName As String,
                                         ByVal seriesId As Integer, ByVal logger As Logger, token As CancellationToken) As XmlElement
            token.ThrowIfCancellationRequested()
            Try
                Dim entry = zip.Entries.FirstOrDefault(Function(item) String.Equals(item.Name, fileName, StringComparison.OrdinalIgnoreCase))
                If entry IsNot Nothing Then
                    Using content = entry.Open(), reader = XmlReader.Create(content, New XmlReaderSettings With {.DtdProcessing = DtdProcessing.Prohibit})
                        Dim document As New XmlDocument()
                        document.Load(reader)
                        ' A declaration or comment can change a document's child indexes.
                        If String.Equals(document.DocumentElement?.Name, rootName, StringComparison.OrdinalIgnoreCase) Then
                            Return document.DocumentElement
                        End If
                    End Using
                End If
                logger.Warn("TVDB archive for series {0} has no {1} root in {2}.", seriesId, rootName, fileName)
            Catch ex As Exception When TypeOf ex Is XmlException OrElse TypeOf ex Is InvalidDataException
                logger.Warn("TVDB archive for series {0} has unreadable {1} ({2}).", seriesId, fileName, ex.GetType().Name)
            End Try

            Return Nothing
        End Function

        Private Shared Function ReadRecords(Of T As {IXmlSerializer, New})(root As XmlElement, recordName As String,
                                                                           seriesId As Integer, logger As Logger, token As CancellationToken,
                                                                           ByRef complete As Boolean) As List(Of T)
            Dim records As New List(Of T)
            If root Is Nothing Then
                complete = False
                Return records
            End If
            For Each element In root.ChildNodes.OfType(Of XmlElement)()
                token.ThrowIfCancellationRequested()
                If Not String.Equals(element.Name, recordName, StringComparison.OrdinalIgnoreCase) Then Continue For

                Dim record As New T()
                Try
                    record.Deserialize(element)
                Catch ex As Exception When TypeOf ex Is FormatException OrElse TypeOf ex Is OverflowException OrElse TypeOf ex Is ArgumentException
                    complete = False
                    logger.Warn("TVDB archive for series {0} has an invalid {1} record ({2}).", seriesId, recordName, ex.GetType().Name)
                    Continue For
                End Try
                records.Add(record)
            Next
            Return records
        End Function

    End Class

End Namespace
