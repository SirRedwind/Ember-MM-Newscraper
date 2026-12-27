Imports System.Diagnostics
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Threading.Tasks
Imports NLog

Public NotInheritable Class MediaInfoOperationContext

    Private _failureCount As Integer
    Private _scanCount As Integer
    Private _reuseCount As Integer
    Private ReadOnly _cancellationPending As Func(Of Boolean)

    Public Sub New()
        Me.New(Nothing)
    End Sub

    Public Sub New(cancellationPending As Func(Of Boolean))
        _cancellationPending = cancellationPending
    End Sub

    Public ReadOnly Property ScanCount As Integer
        Get
            Return Threading.Volatile.Read(_scanCount)
        End Get
    End Property

    Public ReadOnly Property ReuseCount As Integer
        Get
            Return Threading.Volatile.Read(_reuseCount)
        End Get
    End Property

    Friend Function IsCancelled() As Boolean
        Return _cancellationPending IsNot Nothing AndAlso _cancellationPending()
    End Function

    Friend Sub RecordScan()
        Threading.Interlocked.Increment(_scanCount)
    End Sub

    Friend Sub RecordReuse()
        Threading.Interlocked.Increment(_reuseCount)
    End Sub

    Public ReadOnly Property FailureCount As Integer
        Get
            Return Threading.Interlocked.CompareExchange(_failureCount, 0, 0)
        End Get
    End Property

    Friend Sub RecordFailure()
        Threading.Interlocked.Increment(_failureCount)
    End Sub

End Class

Friend NotInheritable Class MediaInfoProcessRunner

    Friend Const DefaultTimeoutMilliseconds As Integer = 120000

    Private Const SEM_NOGPFAULTERRORBOX As UInteger = &H2UI
    Private Shared ReadOnly _processStartLock As New Object

    Friend Enum CompletionStatus
        Success
        NoMetadata
        MissingFile
        ProcessStartFailure
        Timeout
        ParserExitFailure
        NativeCrash
        MalformedOutput
        Cancelled
    End Enum

    Friend NotInheritable Class ProcessResult
        Friend Property ElapsedMilliseconds As Long
        Friend Property ExitCode As Integer?
        Friend Property FilePath As String = String.Empty
        Friend Property StandardError As String = String.Empty
        Friend Property StandardOutput As String = String.Empty
        Friend Property Status As CompletionStatus
    End Class

    Private Shared ReadOnly _logger As Logger = LogManager.GetCurrentClassLogger()

    <DllImport("kernel32.dll")>
    Private Shared Function GetErrorMode() As UInteger
    End Function

    <DllImport("kernel32.dll")>
    Private Shared Function SetErrorMode(ByVal mode As UInteger) As UInteger
    End Function

    Private Sub New()
    End Sub

    Friend Shared ReadOnly Property ExecutablePath As String
        Get
            Return Path.Combine(Functions.AppPath, "Bin", "MediaInfo.exe")
        End Get
    End Property

    Friend Shared Function Run(ByVal filePath As String, Optional ByVal timeoutMilliseconds As Integer = DefaultTimeoutMilliseconds,
                               Optional ByVal operationContext As MediaInfoOperationContext = Nothing) As ProcessResult
        Dim result As New ProcessResult With {.FilePath = filePath}
        Dim timer As Stopwatch = Stopwatch.StartNew()

        Try
            If operationContext?.IsCancelled() = True Then
                result.Status = CompletionStatus.Cancelled
                Return result
            End If
            If String.IsNullOrEmpty(filePath) OrElse Not File.Exists(filePath) Then
                result.Status = CompletionStatus.MissingFile
                LogFailure(result, "Media file does not exist")
                Return result
            End If

            If Not File.Exists(ExecutablePath) Then
                result.Status = CompletionStatus.ProcessStartFailure
                LogFailure(result, String.Format("Bundled MediaInfo executable was not found: {0}", ExecutablePath))
                Return result
            End If

            Dim startInfo As New ProcessStartInfo With {
                .Arguments = String.Format("--Output=JSON --ParseSpeed=0 ""{0}""", LongPaths.ForTool(filePath)),
                .CreateNoWindow = True,
                .FileName = ExecutablePath,
                .RedirectStandardError = True,
                .RedirectStandardOutput = True,
                .UseShellExecute = False,
                .WindowStyle = ProcessWindowStyle.Hidden
            }

            Using mediaInfoProcess As New Process With {.StartInfo = startInfo}
                Dim processStarted As Boolean

                'SetErrorMode is process-wide. Serialize only the small inheritance window,
                'then immediately restore Ember's previous mode after the child is created.
                SyncLock _processStartLock
                    If operationContext?.IsCancelled() = True Then
                        result.Status = CompletionStatus.Cancelled
                        Return result
                    End If
                    Dim previousErrorMode As UInteger = GetErrorMode()
                    SetErrorMode(previousErrorMode Or SEM_NOGPFAULTERRORBOX)
                    Try
                        processStarted = mediaInfoProcess.Start()
                    Finally
                        SetErrorMode(previousErrorMode)
                    End Try
                End SyncLock

                If Not processStarted Then
                    result.Status = CompletionStatus.ProcessStartFailure
                    LogFailure(result, "MediaInfo process did not start")
                    Return result
                End If
                operationContext?.RecordScan()

                Dim stdoutTask As Task(Of String) = mediaInfoProcess.StandardOutput.ReadToEndAsync()
                Dim stderrTask As Task(Of String) = mediaInfoProcess.StandardError.ReadToEndAsync()

                Dim waitTimer As Stopwatch = Stopwatch.StartNew()
                Dim exited As Boolean = False
                Do
                    Dim remaining = CInt(Math.Max(0L, timeoutMilliseconds - waitTimer.ElapsedMilliseconds))
                    exited = mediaInfoProcess.WaitForExit(If(operationContext Is Nothing, remaining, Math.Min(100, remaining)))
                    If exited OrElse operationContext?.IsCancelled() = True OrElse remaining = 0 Then Exit Do
                Loop

                If Not exited Then
                    result.Status = If(operationContext?.IsCancelled() = True, CompletionStatus.Cancelled, CompletionStatus.Timeout)
                    Try
                        If Not mediaInfoProcess.HasExited Then mediaInfoProcess.Kill()
                        mediaInfoProcess.WaitForExit(5000)
                    Catch ex As Exception
                        _logger.Warn(ex, String.Format("[MediaInfo] [{0}] Failed to terminate process for {1}", result.Status, filePath))
                    End Try
                    If result.Status = CompletionStatus.Cancelled Then Return result
                    CaptureOutput(result, stdoutTask, stderrTask)
                    LogFailure(result, String.Format("MediaInfo process exceeded the {0} ms timeout", timeoutMilliseconds))
                    Return result
                End If

                If operationContext?.IsCancelled() = True Then
                    result.Status = CompletionStatus.Cancelled
                    Return result
                End If

                CaptureOutput(result, stdoutTask, stderrTask)
                result.ExitCode = mediaInfoProcess.ExitCode

                If mediaInfoProcess.ExitCode < 0 Then
                    result.Status = CompletionStatus.NativeCrash
                    LogFailure(result, String.Format("MediaInfo process terminated unexpectedly ({0})", FormatExitCode(mediaInfoProcess.ExitCode)))
                ElseIf mediaInfoProcess.ExitCode <> 0 Then
                    result.Status = CompletionStatus.ParserExitFailure
                    LogFailure(result, String.Format("MediaInfo process exited with code {0}", mediaInfoProcess.ExitCode))
                Else
                    result.Status = CompletionStatus.Success
                End If
            End Using
        Catch ex As Exception
            result.Status = CompletionStatus.ProcessStartFailure
            _logger.Warn(ex, String.Format("[MediaInfo] [Failed] [ProcessStartFailure] {0}{1}Unable to start or execute the bundled MediaInfo process. Media metadata skipped/preserved; processing continued.", filePath, Environment.NewLine))
        Finally
            timer.Stop()
            result.ElapsedMilliseconds = timer.ElapsedMilliseconds
        End Try

        Return result
    End Function

    Private Shared Sub CaptureOutput(ByVal result As ProcessResult, ByVal stdoutTask As Task(Of String), ByVal stderrTask As Task(Of String))
        Try
            Task.WaitAll(New Task() {stdoutTask, stderrTask}, 5000)
        Catch
            'The process status remains authoritative if output capture does not complete.
        End Try

        If stdoutTask.IsCompleted AndAlso Not stdoutTask.IsFaulted Then result.StandardOutput = stdoutTask.Result
        If stderrTask.IsCompleted AndAlso Not stderrTask.IsFaulted Then result.StandardError = stderrTask.Result
    End Sub

    Private Shared Function FormatExitCode(ByVal exitCode As Integer) As String
        Dim unsignedCode As UInteger = BitConverter.ToUInt32(BitConverter.GetBytes(exitCode), 0)
        Return String.Format("0x{0:X8}", unsignedCode)
    End Function

    Private Shared Sub LogFailure(ByVal result As ProcessResult, ByVal reason As String)
        Dim stderrSummary As String = If(result.StandardError, String.Empty).Trim()
        If stderrSummary.Length > 1000 Then stderrSummary = stderrSummary.Substring(0, 1000)

        If String.IsNullOrEmpty(stderrSummary) Then
            _logger.Warn(String.Format("[MediaInfo] [Failed] [{0}] {1}{2}{3}. Media metadata skipped/preserved; processing continued.", result.Status, result.FilePath, Environment.NewLine, reason))
        Else
            _logger.Warn(String.Format("[MediaInfo] [Failed] [{0}] {1}{2}{3}. Media metadata skipped/preserved; processing continued.{2}stderr: {4}", result.Status, result.FilePath, Environment.NewLine, reason, stderrSummary))
        End If
    End Sub

End Class
