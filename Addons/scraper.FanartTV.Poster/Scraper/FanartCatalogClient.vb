Imports System.Diagnostics
Imports System.Net
Imports System.Net.Http
Imports System.Runtime.Serialization
Imports System.Runtime.Serialization.Json
Imports System.Threading
Imports System.Threading.Tasks
Imports NLog

Namespace FanartTVs
    Friend NotInheritable Class FanartCatalogClient
        Private Shared ReadOnly Logger As Logger = LogManager.GetCurrentClassLogger()
        Private Const MaxCachedCatalogs As Integer = 128

        Private ReadOnly _http As HttpClient
        Private ReadOnly _endpoint As Uri
        Private ReadOnly _requestTimeout As TimeSpan
        Private ReadOnly _cacheLifetime As TimeSpan
        Private ReadOnly _cache As New Dictionary(Of Tuple(Of String, String, String), Tuple(Of DateTime, Object))

        Friend Sub New(http As HttpClient, endpoint As Uri, requestTimeout As TimeSpan, cacheLifetime As TimeSpan)
            _http = http
            _endpoint = endpoint
            _requestTimeout = requestTimeout
            _cacheLifetime = cacheLifetime
        End Sub

        Friend Function ReadCatalog(Of T As Class)(resource As String, id As String, projectKey As String, personalKey As String,
                                                   cancellationPending As Func(Of Boolean), isPresent As Func(Of T, Boolean)) As T
            ThrowIfCancelled(cancellationPending)
            Dim path = resource & "/" & Uri.EscapeDataString(id)
            Dim cacheKey = Tuple.Create(path, projectKey, personalKey)
            SyncLock _cache
                Dim cached As Tuple(Of DateTime, Object) = Nothing
                If _cache.TryGetValue(cacheKey, cached) Then
                    If cached.Item1 > DateTime.UtcNow Then
                        Logger.Trace("[FanartTV_Image] {0} catalog cache hit.", resource)
                        Return DirectCast(cached.Item2, T)
                    End If
                    _cache.Remove(cacheKey)
                End If
            End SyncLock

            Dim elapsed = Stopwatch.StartNew()
            Using deadline As New CancellationTokenSource(_requestTimeout)
                Try
                    Dim pending = DownloadCatalogAsync(Of T)(path, projectKey, personalKey, deadline.Token)
                    If cancellationPending IsNot Nothing Then
                        While Task.WaitAny({pending}, 50) = -1
                            If cancellationPending() Then deadline.Cancel()
                        End While
                    End If
                    Dim result = pending.GetAwaiter().GetResult()
                    ThrowIfCancelled(cancellationPending)
                    If result IsNot Nothing AndAlso isPresent(result) Then
                        SyncLock _cache
                            If _cache.Count >= MaxCachedCatalogs Then
                                _cache.Remove(_cache.OrderBy(Function(entry) entry.Value.Item1).First().Key)
                            End If
                            _cache(cacheKey) = Tuple.Create(DateTime.UtcNow.Add(_cacheLifetime), CType(result, Object))
                        End SyncLock
                        Return result
                    End If
                Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse
                                            TypeOf ex Is SerializationException OrElse TypeOf ex Is IO.IOException OrElse
                                            TypeOf ex Is Xml.XmlException OrElse TypeOf ex Is FormatException
                    ThrowIfCancelled(cancellationPending)
                    Dim reason = If(deadline.IsCancellationRequested, "request deadline exceeded", ex.GetType().Name)
                    Logger.Warn("[FanartTV_Image] {0} catalog request failed: {1}", resource, reason)
                Finally
                    Logger.Trace("[FanartTV_Image] {0} catalog request elapsedMs={1}", resource, elapsed.ElapsedMilliseconds)
                End Try
            End Using
            Return Nothing
        End Function

        Private Async Function DownloadCatalogAsync(Of T As Class)(path As String, projectKey As String, personalKey As String,
                                                                    token As CancellationToken) As Task(Of T)
            Using request As New HttpRequestMessage(HttpMethod.Get, New Uri(_endpoint, path))
                request.Headers.Add("api-key", projectKey)
                If Not String.IsNullOrWhiteSpace(personalKey) Then request.Headers.Add("client-key", personalKey)
                Using response = Await _http.SendAsync(request, token).ConfigureAwait(False)
                    If response.StatusCode = HttpStatusCode.NotFound Then Return Nothing
                    response.EnsureSuccessStatusCode()
                    Using body = Await response.Content.ReadAsStreamAsync().ConfigureAwait(False)
                        token.ThrowIfCancellationRequested()
                        Return DirectCast(New DataContractJsonSerializer(GetType(T)).ReadObject(body), T)
                    End Using
                End Using
            End Using
        End Function

        Friend Shared Sub ThrowIfCancelled(cancellationPending As Func(Of Boolean))
            If If(cancellationPending?.Invoke(), False) Then Throw New OperationCanceledException()
        End Sub
    End Class
End Namespace
