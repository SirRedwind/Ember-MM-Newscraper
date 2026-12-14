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

Imports NLog
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq
Imports System.IO
Imports System.Threading
Imports System.Runtime.CompilerServices
Imports System.Text.RegularExpressions
Imports System.Web
Imports System.Threading.Tasks

'The InternalsVisibleTo is required for unit testing the friend methods
<Assembly: InternalsVisibleTo("EmberAPI_Test")>

Namespace YouTube

    Public Class Scraper

#Region "Fields"

        Shared _Logger As Logger = LogManager.GetCurrentClassLogger()

        Private Shared ReadOnly RequestTimeout As TimeSpan = TimeSpan.FromSeconds(8)

#End Region 'Fields

#Region "Methods"

        Private Shared Function ConvertAudioBitrate(ByVal bitrate As Integer) As Enums.AudioBitrate
            Select Case bitrate
                Case 48
                    Return Enums.AudioBitrate.Q48kbps
                Case 64
                    Return Enums.AudioBitrate.Q64kbps
                Case 128
                    Return Enums.AudioBitrate.Q128kbps
                Case 192
                    Return Enums.AudioBitrate.Q192kbps
                Case 256
                    Return Enums.AudioBitrate.Q256kbps
                Case 384
                    Return Enums.AudioBitrate.Q384kbps
                Case 512
                    Return Enums.AudioBitrate.Q512kbps
                Case Else
                    Return Enums.AudioBitrate.UNKNOWN
            End Select
        End Function

        Private Shared Function ConvertAudioCodec(mimeType As String) As Enums.AudioCodec
            If mimeType.Contains("mp4a") Then Return Enums.AudioCodec.AAC
            If mimeType.Contains("opus") Then Return Enums.AudioCodec.Opus
            If mimeType.Contains("vorbis") Then Return Enums.AudioCodec.Vorbis
            Return Enums.AudioCodec.UNKNOWN
        End Function

        Public Shared Function CreateCandidate(videoIdOrUrl As String, Optional title As String = Nothing) As MediaContainers.MediaFile
            Dim id = If(videoIdOrUrl, String.Empty).Trim()
            Dim urlId As String = Nothing
            If UrlUtils.GetVideoIDFromURL(id, urlId) Then id = urlId
            If Not Regex.IsMatch(id, "\A[A-Za-z0-9_-]{11}\z") Then Return Nothing

            Return New MediaContainers.MediaFile With {
                .Source = "YouTube",
                .Title = If(String.IsNullOrWhiteSpace(title), id, title),
                .UrlForNfo = "http://www.youtube.com/watch?v=" & id,
                .UrlWebsite = "https://www.youtube.com/watch?v=" & id
            }
        End Function

        Public Shared Function IsCandidate(file As MediaContainers.MediaFile) As Boolean
            Return file IsNot Nothing AndAlso file.Source = "YouTube" AndAlso UrlUtils.IsYouTubeUrl(file.UrlWebsite)
        End Function

        ' Keep the existing entry point for callers that explicitly request details.
        Public Shared Function GetVideoDetails(videoIdOrUrl As String) As MediaContainers.MediaFile
            Dim file = CreateCandidate(videoIdOrUrl)
            If file IsNot Nothing Then ResolveStreams(file, False, Nothing)
            Return file
        End Function

        Public Shared Function ResolveStreams(file As MediaContainers.MediaFile, audioOnly As Boolean,
                                              cancellationPending As Func(Of Boolean)) As Boolean
            Return ResolveStreams(file, audioOnly, cancellationPending, RequestTimeout, AddressOf DownloadPage)
        End Function

        Friend Shared Function ResolveStreams(file As MediaContainers.MediaFile, audioOnly As Boolean,
                                               cancellationPending As Func(Of Boolean), timeout As TimeSpan,
                                               request As Func(Of String, CancellationToken, String)) As Boolean
            ThrowIfCancelled(cancellationPending)
            If Not IsCandidate(file) Then Return False
            Dim kind = If(audioOnly, MediaContainers.MediaFile.StreamCollection.StreamType.Audio,
                          MediaContainers.MediaFile.StreamCollection.StreamType.Video)
            If file.Streams.Variants.Any(Function(item) item.StreamType = kind) Then Return True

            Dim response = RunRequest(Function(token)
                                          Dim page = request(file.UrlWebsite, token)
                                          Return Task.FromResult(ReadStreams(page, token))
                                      End Function, "stream resolution", cancellationPending, timeout)
            If response Is Nothing Then Return False
            response.Streams.BuildStreamVariants(audioOnly)
            ThrowIfCancelled(cancellationPending)
            If Not response.Streams.Variants.Any(Function(item) item.StreamType = kind) Then Return False
            For Each item In response.Streams.Variants
                item.UrlForNfo = file.UrlForNfo
            Next
            file.Streams = response.Streams
            If Not String.IsNullOrWhiteSpace(response.Title) Then file.Title = response.Title
            If Not String.IsNullOrWhiteSpace(response.Duration) Then file.Duration = response.Duration
            Return True
        End Function

        Private NotInheritable Class StreamResponse
            Public Property Title As String
            Public Property Duration As String
            Public Property Streams As MediaContainers.MediaFile.StreamCollection
        End Class

        Private Shared Function ReadStreams(page As String, token As CancellationToken) As StreamResponse
            Dim data = ReadPageData(page, "ytInitialPlayerResponse")
            Dim status = data?.SelectToken("playabilityStatus.status")?.Value(Of String)()
            If Not String.Equals(status, "OK", StringComparison.Ordinal) Then
                Dim reason = If(String.Equals(status, "LOGIN_REQUIRED", StringComparison.Ordinal), "sign-in required or bot check",
                                If(status Is Nothing, "player response unavailable", "video is unavailable or restricted"))
                _Logger.Warn("YouTube stream resolution: {0}", reason)
                Return Nothing
            End If

            ' Use direct HTTPS streams offered by the normal watch page. Ciphered entries and alternate
            ' clients are outside this path. The watch URL remains available for browser playback.
            Dim streams As New MediaContainers.MediaFile.StreamCollection
            For Each entry In data.SelectTokens("streamingData.formats[*]").OfType(Of JObject)()
                token.ThrowIfCancellationRequested()
                AddStream(streams, entry, False)
            Next
            For Each entry In data.SelectTokens("streamingData.adaptiveFormats[*]").OfType(Of JObject)()
                token.ThrowIfCancellationRequested()
                AddStream(streams, entry, True)
            Next
            streams.AudioStreams.Sort()
            streams.VideoStreams.Sort()
            Return New StreamResponse With {
                .Title = data.SelectToken("videoDetails.title")?.Value(Of String)(),
                .Duration = StringUtils.SecondsToDuration(data.SelectToken("videoDetails.lengthSeconds")?.Value(Of String)()),
                .Streams = streams
            }
        End Function

        Public Shared Function SearchOnYouTube(searchString As String, audioStreamsOnly As Boolean) As List(Of MediaContainers.MediaFile)
            Return SearchCandidates(searchString, Nothing)
        End Function

        Public Shared Function SearchCandidates(searchString As String,
                                                cancellationPending As Func(Of Boolean)) As List(Of MediaContainers.MediaFile)
            If String.IsNullOrWhiteSpace(searchString) Then Return New List(Of MediaContainers.MediaFile)
            Dim url = "https://www.youtube.com/results?search_query=" & HttpUtility.UrlEncode(searchString) & "&sp=EgIQAQ%253D%253D"
            Dim page = RunRequest(Function(token) Task.FromResult(DownloadPage(url, token)),
                                  "search", cancellationPending, RequestTimeout)
            Return ParseSearchResults(page, cancellationPending)
        End Function

        Private Shared Function DownloadPage(url As String, token As CancellationToken) As String
            Using transport As New HTTP()
                Return transport.DownloadYouTubePage(url, token)
            End Using
        End Function

        Friend Shared Function ParseSearchResults(page As String, cancellationPending As Func(Of Boolean)) As List(Of MediaContainers.MediaFile)
            Dim candidates As New List(Of MediaContainers.MediaFile)
            If String.IsNullOrEmpty(page) Then Return candidates
            Try
                Dim data = ReadPageData(page, "ytInitialData")
                If data Is Nothing Then Return candidates
                Dim ids As New HashSet(Of String)(StringComparer.Ordinal)
                For Each video In data.SelectTokens("$..videoRenderer").OfType(Of JObject)()
                    ThrowIfCancelled(cancellationPending)
                    Dim id = video.Value(Of String)("videoId")
                    If String.IsNullOrEmpty(id) OrElse Not ids.Add(id) Then Continue For
                    Dim candidate = CreateCandidate(id, ReadSearchText(video("title")))
                    If candidate Is Nothing Then Continue For
                    candidate.Scraper = "Search"
                    candidate.Duration = ReadSearchText(video("lengthText"))
                    candidates.Add(candidate)
                Next
            Catch ex As Exception When TypeOf ex Is JsonException OrElse TypeOf ex Is RegexMatchTimeoutException
                _Logger.Warn("YouTube search response could not be read: {0}", ex.GetType().Name)
            End Try
            Return candidates
        End Function

        Private Shared Function ReadPageData(page As String, variable As String) As JToken
            If String.IsNullOrEmpty(page) Then Return Nothing
            Dim marker = Regex.Match(page, "\b" & variable & "(?:[""']\])?\s*=\s*(?=\{)", RegexOptions.None, TimeSpan.FromSeconds(1))
            If Not marker.Success Then Return Nothing
            Using reader As New JsonTextReader(New StringReader(page.Substring(marker.Index + marker.Length)))
                Return JToken.ReadFrom(reader)
            End Using
        End Function

        Private Shared Function ReadSearchText(value As JToken) As String
            Dim text = TryCast(value, JObject)
            If text Is Nothing Then Return String.Empty
            Dim simpleText = text.Value(Of String)("simpleText")
            If simpleText IsNot Nothing Then Return simpleText
            Return String.Concat(text.SelectTokens("runs[*].text").Values(Of String)())
        End Function

        Friend Shared Function RunRequest(Of T As Class)(request As Func(Of CancellationToken, Task(Of T)), operation As String,
                                                         cancellationPending As Func(Of Boolean), timeout As TimeSpan) As T
            ThrowIfCancelled(cancellationPending)
            Using deadline As New CancellationTokenSource(timeout)
                Dim token = deadline.Token
                Dim pending = Task.Run(Function() request(token), token)
                Try
                    While Task.WaitAny({pending}, 50, token) = -1
                        If If(cancellationPending?.Invoke(), False) Then deadline.Cancel()
                    End While
                    ThrowIfCancelled(cancellationPending)
                    token.ThrowIfCancellationRequested()
                    Return pending.GetAwaiter().GetResult()
                Catch ex As Exception
                    ' Observe a transport failure even if the bounded caller has already stopped waiting.
                    If Not pending.IsCompleted Then
                        Dim observe = pending.ContinueWith(Sub(failed) GC.KeepAlive(failed.Exception),
                                                          CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default)
                    ElseIf pending.IsFaulted Then
                        GC.KeepAlive(pending.Exception)
                    End If
                    ThrowIfCancelled(cancellationPending)
                    Dim reason = If(token.IsCancellationRequested, "deadline exceeded", ex.GetType().Name)
                    _Logger.Warn("YouTube {0}: {1}", operation, reason)
                    Return Nothing
                End Try
            End Using
        End Function

        Private Shared Sub ThrowIfCancelled(cancellationPending As Func(Of Boolean))
            If If(cancellationPending?.Invoke(), False) Then Throw New OperationCanceledException()
        End Sub

        Private Shared Sub AddStream(streams As MediaContainers.MediaFile.StreamCollection, entry As JObject, adaptive As Boolean)
            Dim url As Uri = Nothing
            Dim rawUrl = entry.Value(Of String)("url")
            If Uri.TryCreate(rawUrl, UriKind.Absolute, url) AndAlso url.Scheme = Uri.UriSchemeHttps AndAlso
                (url.IdnHost = "googlevideo.com" OrElse url.IdnHost.EndsWith(".googlevideo.com", StringComparison.OrdinalIgnoreCase)) Then
                Dim mimeType = If(entry.Value(Of String)("mimeType"), String.Empty)
                Dim extension As String
                Select Case mimeType.Split(";"c)(0).Trim()
                    Case "video/mp4"
                        extension = ".mp4"
                    Case "audio/mp4"
                        extension = ".m4a"
                    Case "video/webm", "audio/webm"
                        extension = ".webm"
                    Case "video/3gpp"
                        extension = ".3gp"
                    Case "video/x-flv"
                        extension = ".flv"
                    Case Else
                        Return
                End Select
                Dim audioStream As MediaContainers.MediaFile.AudioStream = Nothing
                Dim videoStream As MediaContainers.MediaFile.VideoStream = Nothing
                Dim itag = entry.Value(Of Integer?)("itag").GetValueOrDefault()
                Select Case itag
                    Case 5 'FLV
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H263,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 6 'FLV
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H263,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 13 'ThreeGP
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H263,
                            .Resolution = Enums.VideoResolution.SQ144p15fps
                        }
                    Case 17 'ThreeGP
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ144p
                        }
                    Case 18 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 22 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 34 'FLV
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 35 'FLV
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 36 'ThreeGP
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 37 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 38 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD2160p
                        }
                    Case 43 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 44 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 45 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 46 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 82 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 83 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 84 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 85 'MP4
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 100 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 101 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 102 'WebM
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 133 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 134 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 135 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 136 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 137 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 139 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC,
                            .Bitrate = Enums.AudioBitrate.Q48kbps
                        }
                    Case 140 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC,
                            .Bitrate = Enums.AudioBitrate.Q128kbps
                        }
                    Case 141 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC,
                            .Bitrate = Enums.AudioBitrate.Q256kbps
                        }
                    Case 160 'DASH (video only, 15 fps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.SQ144p15fps
                        }
                    Case 167 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 168 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 171 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Vorbis,
                            .Bitrate = Enums.AudioBitrate.Q128kbps
                        }
                    Case 172 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Vorbis,
                            .Bitrate = Enums.AudioBitrate.Q192kbps
                        }
                    Case 218 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 219 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP8,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 242 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 243 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 244 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 245 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 246 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 247 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 248 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 249 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Opus,
                            .Bitrate = Enums.AudioBitrate.Q48kbps
                        }
                    Case 250 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Opus,
                            .Bitrate = Enums.AudioBitrate.Q64kbps
                        }
                    Case 251 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Opus,
                            .Bitrate = Enums.AudioBitrate.Q128kbps
                        }
                    Case 256 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q192kbps
                        }
                    Case 258 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q384kbps
                        }
                    Case 264 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD1440p
                        }
                    Case 266 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD2160p
                        }
                    Case 271 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD1440p
                        }
                    Case 272 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD2160p
                        }
                    Case 278 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.SQ144p
                        }
                    Case 298 'DASH (video only, 60 fps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD720p60fps
                        }
                    Case 299 'DASH (video only, 60 fps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.H264,
                            .Resolution = Enums.VideoResolution.HD1080p60fps
                        }
                    Case 302 'DASH (video only, 60 fps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD720p60fps
                        }
                    Case 303 'DASH (video only, 60 FPSfps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD1080p60fps
                        }
                    Case 308 'DASH (video only, 60 FPSfps)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD1440p
                        }
                    Case 313 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.VP9,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 325 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.DTSE_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q384kbps
                        }
                    Case 327 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AAC_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q256kbps
                        }
                    Case 328 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.EC3_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q384kbps
                        }
                    Case 380 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.AC3_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q384kbps
                        }
                    Case 339 'DASH (audio only)
                        audioStream = New MediaContainers.MediaFile.AudioStream With {
                            .Codec = Enums.AudioCodec.Vorbis_SPATIAL,
                            .Bitrate = Enums.AudioBitrate.Q256kbps
                        }
                    Case 394 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.SQ144p
                        }
                    Case 395 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.SQ240p
                        }
                    Case 396 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.SQ360p
                        }
                    Case 397 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.HQ480p
                        }
                    Case 398 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.HD720p
                        }
                    Case 399 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.HD1080p
                        }
                    Case 400 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.HD1440p
                        }
                    Case 401 'DASH (video only)
                        videoStream = New MediaContainers.MediaFile.VideoStream With {
                            .Codec = Enums.VideoCodec.AV1,
                            .Resolution = Enums.VideoResolution.HD2160p
                        }
                    Case Else
                        _Logger.Trace("Unknown YouTube ITAG: {0}", itag)
                End Select

                If videoStream IsNot Nothing Then
                    videoStream.FileExtension = extension
                    videoStream.StreamUrl = rawUrl
                    videoStream.IsAdaptive = adaptive
                    If Not adaptive Then
                        videoStream.AudioBitrate = ConvertAudioBitrate(If(entry.Value(Of Integer?)("audioBitrate"), 0))
                        videoStream.AudioCodec = ConvertAudioCodec(mimeType)
                    End If
                    streams.VideoStreams.Add(videoStream)
                ElseIf audioStream IsNot Nothing Then
                    audioStream.FileExtension = extension
                    audioStream.StreamUrl = rawUrl
                    streams.AudioStreams.Add(audioStream)
                End If
            End If
        End Sub

#End Region 'Methods

        '#Region "Nested Types"

        '        Public Class VideoInfo

        '#Region "Properties"

        '            Public Property playabilityStatus As New PlayabilityStatusItem
        '            Public Property streamingData As New StreamingDataItem
        '            Public Property videoDetails As New VideoDetailsItem

        '#End Region 'Properties

        '#Region "Nested Types"

        '            Public Class PlayabilityStatusItem
        '                Public Property status As String
        '                Public Property playableInEmbed As Boolean
        '                Public Property contextParams As String
        '            End Class

        '            Public Class Format
        '                Public Property itag As Integer
        '                Public Property url As String
        '                Public Property mimeType As String
        '                Public Property bitrate As Integer
        '                Public Property width As Integer
        '                Public Property height As Integer
        '                Public Property lastModified As String
        '                Public Property contentLength As String
        '                Public Property quality As String
        '                Public Property qualityLabel As String
        '                Public Property projectionType As String
        '                Public Property averageBitrate As Integer
        '                Public Property audioQuality As String
        '                Public Property approxDurationMs As String
        '                Public Property audioSampleRate As String
        '                Public Property audioChannels As Integer
        '                Public Property signatureCipher As String
        '            End Class

        '            Public Class Range
        '                Public Property start As String
        '                Public Property [end] As String
        '            End Class

        '            Public Class ColorInfo
        '                Public Property primaries As String
        '                Public Property transferCharacteristics As String
        '                Public Property matrixCoefficients As String
        '            End Class

        '            Public Class AdaptiveFormat
        '                Inherits Format
        '                Public Property initRange As New Range
        '                Public Property indexRange As New Range
        '                Public Property fps As Integer
        '                Public Property colorInfo As New ColorInfo
        '                Public Property highReplication As Boolean?
        '            End Class

        '            Public Class StreamingDataItem
        '                Public Property expiresInSeconds As String
        '                Public Property formats As Format()
        '                Public ReadOnly Property HasStreams As Boolean
        '                    Get
        '                        Return formats IsNot Nothing AndAlso formats.Count > 0 OrElse adaptiveFormats IsNot Nothing AndAlso adaptiveFormats.Count > 0
        '                    End Get
        '                End Property
        '                Public Property adaptiveFormats As AdaptiveFormat()
        '            End Class

        '            Public Class VideoDetailsItem
        '                Public Property videoId As String
        '                Public Property title As String
        '                Public Property lengthSeconds As String
        '                Public Property keywords As String()
        '                Public Property channelId As String
        '                Public Property isOwnerViewing As Boolean
        '                Public Property shortDescription As String
        '                Public Property isCrawlable As Boolean
        '                Public Property averageRating As Double
        '                Public Property allowRatings As Boolean
        '                Public Property viewCount As String
        '                Public Property author As String
        '                Public Property isPrivate As Boolean
        '                Public Property isUnpluggedCorpus As Boolean
        '                Public Property isLiveContent As Boolean
        '            End Class

        '#End Region 'Nested Types

        '        End Class

        '#End Region 'Nested Types

    End Class

    Public Class UrlUtils

#Region "Fields"

#End Region 'Fields

#Region "Methods"

        Public Shared Function GetVideoIDFromURL(url As String, ByRef id As String) As Boolean
            id = String.Empty
            If String.IsNullOrWhiteSpace(url) Then Return False
            Dim address As Uri = Nothing
            If Not Uri.TryCreate(If(url.Contains("://"), url, "https://" & url), UriKind.Absolute, address) OrElse
                (address.Scheme <> Uri.UriSchemeHttp AndAlso address.Scheme <> Uri.UriSchemeHttps) Then Return False
            Dim host = address.IdnHost.ToLowerInvariant()
            Dim path = address.AbsolutePath.Trim("/"c).Split("/"c)
            Dim value As String = Nothing
            If host = "youtu.be" AndAlso path.Length = 1 Then
                value = path(0)
            ElseIf host = "youtube.com" OrElse host = "www.youtube.com" OrElse host = "m.youtube.com" OrElse host = "music.youtube.com" OrElse
                host = "www.youtube-nocookie.com" OrElse host = "youtube-nocookie.com" Then
                If path.Length = 1 AndAlso path(0) = "watch" Then
                    value = HttpUtility.ParseQueryString(address.Query)("v")
                ElseIf path.Length = 2 AndAlso {"embed", "shorts", "live", "v"}.Contains(path(0)) Then
                    value = path(1)
                End If
            End If
            If value Is Nothing OrElse Not Regex.IsMatch(value, "\A[A-Za-z0-9_-]{11}\z") Then Return False
            id = value
            Return True
        End Function

        Public Shared Function IsYouTubeUrl(url As String) As Boolean
            Dim id As String = Nothing
            Return GetVideoIDFromURL(url, id)
        End Function

#End Region 'Methods

    End Class

End Namespace
