Imports System.IO
Imports System.IO.Compression
Imports System.Net
Imports System.Xml
Imports NLog
Imports TVDB.Interfaces
Imports TVDB.Model

Namespace TVDBs

    Friend NotInheritable Class TVDBSeriesArchive

        Friend ReadOnly Property Series As Series
        Friend ReadOnly Property Episodes As New List(Of Episode)
        Friend ReadOnly Property Actors As New List(Of Actor)
        Friend ReadOnly Property Banners As New List(Of Banner)
        Friend ReadOnly Property Language As String

        Friend Shared Async Function Download(ByVal seriesId As Integer, ByVal language As String, ByVal apiKey As String,
                                              ByVal mirror As Mirror, ByVal logger As Logger, ByVal includeSeries As Boolean,
                                              ByVal includeActors As Boolean, ByVal includeBanners As Boolean) As Task(Of TVDBSeriesArchive)
            If seriesId <= 0 OrElse String.IsNullOrEmpty(language) OrElse mirror Is Nothing Then Return Nothing

            Dim url = String.Format("{0}/api/{1}/series/{2}/all/{3}.zip", mirror.Address, apiKey, seriesId, language)
            Dim bytes As Byte()
            Using client As New WebClient()
                bytes = Await client.DownloadDataTaskAsync(url).ConfigureAwait(False)
            End Using

            Using stream As New MemoryStream(bytes, writable:=False), zip As New ZipArchive(stream, ZipArchiveMode.Read)
                Return New TVDBSeriesArchive(zip, seriesId, language, logger, includeSeries, includeActors, includeBanners)
            End Using
        End Function

        Private Sub New(ByVal zip As ZipArchive, ByVal seriesId As Integer, ByVal language As String, ByVal logger As Logger,
                        ByVal includeSeries As Boolean, ByVal includeActors As Boolean, ByVal includeBanners As Boolean)
            Me.Language = language
            If includeSeries Then
                Dim data = ReadRoot(zip, language & ".xml", "Data", seriesId, logger)
                Series = ReadRecords(Of Series)(data, "Series", seriesId, logger).FirstOrDefault()
                Episodes.AddRange(ReadRecords(Of Episode)(data, "Episode", seriesId, logger))
            End If
            If includeActors Then
                Actors.AddRange(ReadRecords(Of Actor)(ReadRoot(zip, "actors.xml", "Actors", seriesId, logger), "Actor", seriesId, logger))
            End If
            If includeBanners Then
                Banners.AddRange(ReadRecords(Of Banner)(ReadRoot(zip, "banners.xml", "Banners", seriesId, logger), "Banner", seriesId, logger))
            End If
        End Sub

        Private Shared Function ReadRoot(ByVal zip As ZipArchive, ByVal fileName As String, ByVal rootName As String,
                                         ByVal seriesId As Integer, ByVal logger As Logger) As XmlElement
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
                                                                                    ByVal seriesId As Integer, ByVal logger As Logger) As IEnumerable(Of T)
            If root Is Nothing Then Return
            For Each element In root.ChildNodes.OfType(Of XmlElement)()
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
