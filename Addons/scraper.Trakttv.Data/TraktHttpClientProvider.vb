Imports NLog
Imports System.IO
Imports System.Net
Imports System.Net.Http
Imports System.Net.Http.Headers
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports TraktNet.Requests.Handler

Friend NotInheritable Class TraktHttpClientProvider
    Implements IHttpClientProvider

    Private Const ApiHost As String = "api.trakt.tv"
    Private Const AuthHost As String = "auth.trakt.tv"
    Private Shared ReadOnly Logger As Logger = LogManager.GetCurrentClassLogger()
    Private ReadOnly _client As HttpClient

    Friend Sub New(timeout As TimeSpan)
        Me.New(timeout, New TraktNativeTransport())
    End Sub

    Friend Sub New(timeout As TimeSpan, transport As HttpMessageHandler)
        _client = New HttpClient(New TraktHeadersHandler(transport)) With {.Timeout = timeout}
    End Sub

    Public Function GetHttpClient() As HttpClient Implements IHttpClientProvider.GetHttpClient
        Return _client
    End Function

    Private NotInheritable Class TraktHeadersHandler
        Inherits DelegatingHandler

        Friend Sub New(transport As HttpMessageHandler)
            MyBase.New(transport)
        End Sub

        Protected Overrides Async Function SendAsync(request As HttpRequestMessage, cancellationToken As CancellationToken) As Task(Of HttpResponseMessage)
            Dim destination = request.RequestUri
            If destination.Scheme <> Uri.UriSchemeHttps OrElse Not destination.IsDefaultPort OrElse destination.Host <> ApiHost Then
                Throw New InvalidOperationException("Unexpected Trakt SDK request origin.")
            End If

            Select Case destination.AbsolutePath.TrimEnd("/"c)
                Case "/oauth/token", "/oauth/device/code", "/oauth/device/token"
                    request.RequestUri = New UriBuilder(destination) With {.Host = AuthHost, .Port = -1}.Uri
            End Select

            Dim version = GetType(TraktHttpClientProvider).Assembly.GetName().Version.ToString()
            request.Headers.UserAgent.ParseAdd("EmberMediaManager/" & version)
            If request.Content IsNot Nothing AndAlso request.Content.Headers.ContentType Is Nothing Then
                request.Content.Headers.ContentType = New MediaTypeHeaderValue("application/json")
            End If

            Dim response = Await MyBase.SendAsync(request, cancellationToken).ConfigureAwait(False)
            If response.StatusCode = HttpStatusCode.Forbidden Then
                Dim values As IEnumerable(Of String) = Nothing
                Dim ray As String = Nothing
                If response.Headers.TryGetValues("CF-Ray", values) Then ray = values.FirstOrDefault()
                If ray Is Nothing OrElse Not Regex.IsMatch(ray, "\A[0-9a-fA-F]{8,32}-[A-Z]{3}\z") Then ray = "unavailable"
                Logger.Warn("Trakt {0} {1} returned HTTP 403. HTML={2}; Cloudflare Ray={3}.",
                            request.Method.Method, request.RequestUri.Host,
                            String.Equals(response.Content?.Headers.ContentType?.MediaType, "text/html", StringComparison.OrdinalIgnoreCase), ray)
            End If
            Return response
        End Function
    End Class

    Friend NotInheritable Class TraktNativeTransport
        Inherits DelegatingHandler

        Friend Sub New()
            MyBase.New(New HttpClientHandler With {.AllowAutoRedirect = False})
        End Sub

        Protected Overrides Function SendAsync(request As HttpRequestMessage, token As CancellationToken) As Task(Of HttpResponseMessage)
            If request.Method <> HttpMethod.Get Then Return MyBase.SendAsync(request, token)
            ' .NET Framework HttpClient requires a content body to set Content-Type. Trakt requires the header on GET.
            Return SendGetAsync(request, token)
        End Function

        Private Shared Async Function SendGetAsync(request As HttpRequestMessage, token As CancellationToken) As Task(Of HttpResponseMessage)
            Dim outgoing = WebRequest.CreateHttp(request.RequestUri)
            outgoing.AllowAutoRedirect = False
            outgoing.AutomaticDecompression = DecompressionMethods.GZip Or DecompressionMethods.Deflate
            outgoing.ContentType = "application/json"
            outgoing.UserAgent = request.Headers.UserAgent.ToString()
            For Each header In request.Headers
                If Not String.Equals(header.Key, "User-Agent", StringComparison.OrdinalIgnoreCase) Then
                    outgoing.Headers(header.Key) = String.Join(", ", header.Value)
                End If
            Next

            Using cancellation = token.Register(Sub() outgoing.Abort())
                Try
                    Dim incoming As HttpWebResponse
                    Try
                        incoming = DirectCast(Await outgoing.GetResponseAsync().ConfigureAwait(False), HttpWebResponse)
                    Catch ex As WebException When TypeOf ex.Response Is HttpWebResponse
                        incoming = DirectCast(ex.Response, HttpWebResponse)
                    End Try

                    Using reply As HttpWebResponse = incoming, body As Stream = reply.GetResponseStream(), bytes As New MemoryStream()
                        If body IsNot Nothing Then Await body.CopyToAsync(bytes, 81920, token).ConfigureAwait(False)
                        token.ThrowIfCancellationRequested()
                        Dim response As New HttpResponseMessage(reply.StatusCode) With {
                            .RequestMessage = request, .Content = New ByteArrayContent(bytes.ToArray())
                        }
                        For Each name In reply.Headers.AllKeys
                            If Not String.Equals(name, "Content-Length", StringComparison.OrdinalIgnoreCase) AndAlso
                                Not response.Headers.TryAddWithoutValidation(name, reply.Headers.GetValues(name)) Then
                                response.Content.Headers.TryAddWithoutValidation(name, reply.Headers.GetValues(name))
                            End If
                        Next
                        Return response
                    End Using
                Catch ex As Exception When token.IsCancellationRequested
                    Throw New OperationCanceledException("Trakt request cancelled.", ex, token)
                End Try
            End Using
        End Function
    End Class
End Class
