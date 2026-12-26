Imports System.Collections.Concurrent
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports System.Windows.Forms

''' <summary>
''' Runs work that cannot be interrupted itself. After a cancellation nobody waits for it any longer.
''' </summary>
Public NotInheritable Class CancellableWait

    Private Sub New()
    End Sub

    ''' <param name="work">Has to return its result and must not change anything else, it may still run after the cancellation</param>
    Public Shared Function Run(Of T)(work As Func(Of T), cancellationPending As Func(Of Boolean)) As T
        If cancellationPending Is Nothing Then Return work()
        If cancellationPending() Then Throw New OperationCanceledException()
        Dim pending = Task.Run(work)
        While Task.WaitAny({pending}, 50) = -1
            If cancellationPending() Then
                Dim observe = pending.ContinueWith(Sub(failed) GC.KeepAlive(failed.Exception), CancellationToken.None,
                                                   TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default)
                Throw New OperationCanceledException()
            End If
        End While
        Return pending.GetAwaiter().GetResult()
    End Function

End Class

''' <summary>
''' Downloads the selected images of an item before it is saved: several at a time, without a database transaction, and possible to cancel.
''' </summary>
Public NotInheritable Class ArtworkDownloads

    Friend Const ParallelDownloads As Integer = 4
    Private Shared ReadOnly logger As NLog.Logger = NLog.LogManager.GetCurrentClassLogger()
    'saving loads whatever is left, one after another
    Private Shared ReadOnly MemoryLimit As Long = If(Environment.Is64BitProcess, 256L, 96L) * 1024 * 1024

    Private Sub New()
    End Sub

    ''' <returns><c>False</c> if it was cancelled. The item must not be saved then.</returns>
    Public Shared Function Prepare(item As Database.DBElement, withEpisodes As Boolean, cancellationPending As Func(Of Boolean)) As Boolean
        If cancellationPending IsNot Nothing AndAlso cancellationPending() Then Return False

        Dim jobs = Collect(item, withEpisodes).Where(Function(image) image IsNot Nothing AndAlso image.NeedsDownload).Distinct().
            GroupBy(Function(image) image.URLOriginal, StringComparer.Ordinal).Select(Function(sameUrl) sameUrl.ToArray()).ToArray()
        If jobs.Length = 0 Then Return True

        Dim queue As New ConcurrentQueue(Of MediaContainers.Image())(jobs)
        Dim cancellation As New CancellationTokenSource()
        Dim loadedBytes As Long = 0
        Dim download As Action =
            Sub()
                Dim sameUrl As MediaContainers.Image() = Nothing
                While Not cancellation.IsCancellationRequested AndAlso Interlocked.Read(loadedBytes) < MemoryLimit AndAlso queue.TryDequeue(sameUrl)
                    Try
                        Interlocked.Add(loadedBytes, MediaContainers.Image.DownloadForSaving(sameUrl, item.ContentType, cancellation.Token))
                    Catch ex As OperationCanceledException
                        Return
                    Catch ex As Exception
                        'for example a full cache drive, saving deals with this image
                        logger.Warn("[ArtworkDownloads] {0}", ex.GetBaseException().Message)
                    End Try
                End While
            End Sub
        Dim workers = Enumerable.Range(0, Math.Min(ParallelDownloads, jobs.Length)).Select(Function(number) Task.Run(download)).ToArray()
        Dim finished = Task.WhenAll(workers)
        Dim cleanUp = finished.ContinueWith(Sub(all)
                                                GC.KeepAlive(all.Exception)
                                                cancellation.Dispose()
                                            End Sub, TaskScheduler.Default)
        While Task.WaitAny({finished}, 20) = -1
            If cancellationPending IsNot Nothing AndAlso cancellationPending() Then
                Try
                    cancellation.Cancel()
                Catch ex As ObjectDisposedException
                    'the last image has just arrived
                End Try
                Return False
            End If
            'saving in the main window has always kept it responsive while images are loading
            If Application.MessageLoop Then Application.DoEvents()
        End While
        finished.GetAwaiter().GetResult()
        Return cancellationPending Is Nothing OrElse Not cancellationPending()
    End Function

    Private Shared Iterator Function Collect(item As Database.DBElement, withEpisodes As Boolean) As IEnumerable(Of MediaContainers.Image)
        If item Is Nothing Then Return
        Dim isFile = item.ContentType = Enums.ContentType.Movie OrElse item.ContentType = Enums.ContentType.TVEpisode
        If isFile AndAlso Not item.FilenameSpecified Then Return

        If item.ImagesContainer IsNot Nothing Then
            For Each image In item.ImagesContainer.SelectedImages()
                Yield image
            Next
        End If

        If item.ContentType = Enums.ContentType.TVShow Then
            For Each season In item.Seasons
                For Each image In Collect(season, False)
                    Yield image
                Next
            Next
            If withEpisodes Then
                For Each episode In item.Episodes
                    For Each image In Collect(episode, False)
                        Yield image
                    Next
                Next
            End If
        End If

        Dim actors As List(Of MediaContainers.Person) = Nothing
        Select Case item.ContentType
            Case Enums.ContentType.Movie
                If Master.eSettings.MovieActorThumbsAnyEnabled Then actors = item.Movie?.Actors
            Case Enums.ContentType.TVEpisode
                If Master.eSettings.TVEpisodeActorThumbsAnyEnabled Then actors = item.TVEpisode?.Actors
            Case Enums.ContentType.TVShow
                If Master.eSettings.TVShowActorThumbsAnyEnabled Then actors = item.TVShow?.Actors
        End Select
        If actors Is Nothing Then Return
        For Each actor In actors
            Yield actor.Thumb
        Next
    End Function

End Class
