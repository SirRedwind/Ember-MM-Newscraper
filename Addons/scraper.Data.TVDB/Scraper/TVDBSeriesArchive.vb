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

        Friend ReadOnly Property Series As Series
        Friend ReadOnly Property Episodes As New List(Of Episode)
        Friend ReadOnly Property Actors As New List(Of Actor)
        Friend ReadOnly Property Banners As New List(Of Banner)
        Friend ReadOnly Property Language As String

        Friend Shared Async Function Download(ByVal seriesId As Integer, ByVal language As String, ByVal apiKey As String,
                                              ByVal mirror As Mirror, ByVal logger As Logger, ByVal includeSeries As Boolean,
                                              ByVal includeActors As Boolean, ByVal includeBanners As Boolean,
                                              Optional cancellationToken As CancellationToken = Nothing,
                                              Optional requestTimeout As TimeSpan? = Nothing) As Task(Of TVDBSeriesArchive)
            cancellationToken.ThrowIfCancellationRequested()
            If seriesId <= 0 OrElse String.IsNullOrEmpty(language) OrElse mirror Is Nothing Then Return Nothing

            Dim url = String.Format("{0}/api/{1}/series/{2}/all/{3}.zip", mirror.Address, apiKey, seriesId, language)
            Using deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, CancellationToken.None)
                deadline.CancelAfter(If(requestTimeout, DefaultTimeout))
                Dim token = deadline.Token
                Try
                    Using response = Await Client.GetAsync(url, HttpCompletionOption.ResponseContentRead, token).ConfigureAwait(False)
                        If Not response.IsSuccessStatusCode Then
                            logger.Warn("TVDB archive request for series {0}, language {1}, returned HTTP {2}.", seriesId, language, CInt(response.StatusCode))
                            Return Nothing
                        End If

                        Dim bytes = Await response.Content.ReadAsByteArrayAsync().ConfigureAwait(False)
                        token.ThrowIfCancellationRequested()
                        Using stream As New MemoryStream(bytes, writable:=False), zip As New ZipArchive(stream, ZipArchiveMode.Read)
                            Dim archive As New TVDBSeriesArchive(zip, seriesId, language, logger, includeSeries, includeActors, includeBanners, token)
                            token.ThrowIfCancellationRequested()
                            Return archive
                        End Using
                    End Using
                Catch ex As OperationCanceledException When Not cancellationToken.IsCancellationRequested
                    logger.Warn("TVDB archive request for series {0}, language {1}, exceeded its deadline.", seriesId, language)
                    Return Nothing
                Catch ex As HttpRequestException
                    cancellationToken.ThrowIfCancellationRequested()
                    logger.Warn("TVDB archive request for series {0}, language {1}, failed ({2}).", seriesId, language, ex.GetBaseException().GetType().Name)
                    Return Nothing
                End Try
            End Using
        End Function

        Private Sub New(ByVal zip As ZipArchive, ByVal seriesId As Integer, ByVal language As String, ByVal logger As Logger,
                        ByVal includeSeries As Boolean, ByVal includeActors As Boolean, ByVal includeBanners As Boolean, token As CancellationToken)
            Me.Language = language
            If includeSeries Then
                Dim data = ReadRoot(zip, language & ".xml", "Data", seriesId, logger, token)
                Series = ReadRecords(Of Series)(data, "Series", seriesId, logger, token).FirstOrDefault()
                Episodes.AddRange(ReadRecords(Of Episode)(data, "Episode", seriesId, logger, token))
            End If
            If includeActors Then
                Actors.AddRange(ReadRecords(Of Actor)(ReadRoot(zip, "actors.xml", "Actors", seriesId, logger, token), "Actor", seriesId, logger, token))
            End If
            If includeBanners Then
                Banners.AddRange(ReadRecords(Of Banner)(ReadRoot(zip, "banners.xml", "Banners", seriesId, logger, token), "Banner", seriesId, logger, token))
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

        Private Shared Iterator Function ReadRecords(Of T As {IXmlSerializer, New})(ByVal root As XmlElement, ByVal recordName As String,
                                                                                    ByVal seriesId As Integer, ByVal logger As Logger, token As CancellationToken) As IEnumerable(Of T)
            If root Is Nothing Then Return
            For Each element In root.ChildNodes.OfType(Of XmlElement)()
                token.ThrowIfCancellationRequested()
                If Not String.Equals(element.Name, recordName, StringComparison.OrdinalIgnoreCase) Then Continue For

                Dim record As New T()
                Try
                    record.Deserialize(element)
                Catch ex As Exception When TypeOf ex Is FormatException OrElse TypeOf ex Is OverflowException OrElse TypeOf ex Is ArgumentException
                    logger.Warn("TVDB archive for series {0} has an invalid {1} record ({2}).", seriesId, recordName, ex.GetType().Name)
                    Continue For
                End Try
                Yield record
            Next
        End Function

    End Class

End Namespace
