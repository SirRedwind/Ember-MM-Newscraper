Imports System.Diagnostics
Imports System.IO
Imports System.Runtime.InteropServices
Imports Microsoft.Win32.SafeHandles

Friend NotInheritable Class MediaInfoCache

    Private Const Capacity As Integer = 512
    Private Const MaxOutputLength As Integer = 65536
    Private Shared ReadOnly Lifetime As Long = 15L * 60 * Stopwatch.Frequency
    Private Shared ReadOnly Entries As New Dictionary(Of String, (Stamp As FileStamp, Output As String, Expires As Long))(StringComparer.Ordinal)

    Friend Structure FileStamp
        Friend Identity As (Volume As UInteger, FileHigh As UInteger, FileLow As UInteger)
        Friend Size As (High As UInteger, Low As UInteger)
        Friend Times As (Created As Long, Written As Long, Changed As Long)
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure HandleInformation
        Public Attributes As UInteger
        Public CreationTime As ComTypes.FILETIME
        Public LastAccessTime As ComTypes.FILETIME
        Public LastWriteTime As ComTypes.FILETIME
        Public Volume As UInteger
        Public SizeHigh As UInteger
        Public SizeLow As UInteger
        Public LinkCount As UInteger
        Public FileHigh As UInteger
        Public FileLow As UInteger
    End Structure

    <StructLayout(LayoutKind.Sequential)>
    Private Structure BasicInformation
        Public CreationTime As Long
        Public LastAccessTime As Long
        Public LastWriteTime As Long
        Public ChangeTime As Long
        Public Attributes As UInteger
    End Structure

    <DllImport("kernel32.dll", CharSet:=CharSet.Unicode, ExactSpelling:=True)>
    Private Shared Function CreateFileW(path As String, access As UInteger, share As FileShare, security As IntPtr,
                                        disposition As FileMode, flags As UInteger, template As IntPtr) As SafeFileHandle
    End Function

    <DllImport("kernel32.dll")>
    Private Shared Function GetFileInformationByHandle(handle As SafeFileHandle, ByRef info As HandleInformation) As Boolean
    End Function

    <DllImport("kernel32.dll")>
    Private Shared Function GetFileInformationByHandleEx(handle As SafeFileHandle, infoClass As Integer,
                                                         ByRef info As BasicInformation, size As UInteger) As Boolean
    End Function

    Friend Shared Function ReadStamp(path As String) As FileStamp?
        Const FileReadAttributes As UInteger = &H80UI
        Const FileBasicInfo As Integer = 0
        ' Reopen the path for each check so replacement and SMB reconnects are observable.
        Using handle = CreateFileW(path, FileReadAttributes, FileShare.ReadWrite Or FileShare.Delete, IntPtr.Zero, FileMode.Open, 0UI, IntPtr.Zero)
            If handle.IsInvalid Then Return Nothing

            Dim file As HandleInformation, basic As BasicInformation
            If Not GetFileInformationByHandle(handle, file) OrElse (file.FileHigh = 0 AndAlso file.FileLow = 0) OrElse
                Not GetFileInformationByHandleEx(handle, FileBasicInfo, basic, CUInt(Marshal.SizeOf(Of BasicInformation)())) OrElse
                basic.ChangeTime <= 0 OrElse basic.LastWriteTime <= 0 Then Return Nothing

            Return New FileStamp With {.Identity = (file.Volume, file.FileHigh, file.FileLow), .Size = (file.SizeHigh, file.SizeLow),
                .Times = (basic.CreationTime, basic.LastWriteTime, basic.ChangeTime)}
        End Using
    End Function

    Friend Shared Function TryGetOutput(path As String, stamp As FileStamp?, force As Boolean) As String
        SyncLock Entries
            Dim entry As (Stamp As FileStamp, Output As String, Expires As Long) = Nothing
            If Not Entries.TryGetValue(path, entry) Then Return Nothing
            If Not force AndAlso stamp.HasValue AndAlso entry.Expires > Stopwatch.GetTimestamp() AndAlso
                entry.Stamp.Equals(stamp.Value) Then Return entry.Output
            Entries.Remove(path)
        End SyncLock
        Return Nothing
    End Function

    Friend Shared Sub Forget(path As String)
        SyncLock Entries
            Entries.Remove(path)
        End SyncLock
    End Sub

    Friend Shared Sub Store(path As String, stamp As FileStamp, output As String)
        If output.Length > MaxOutputLength Then Return
        SyncLock Entries
            If Entries.Count >= Capacity AndAlso Not Entries.ContainsKey(path) Then
                Entries.Remove(Entries.OrderBy(Function(entry) entry.Value.Expires).First().Key)
            End If
            Entries(path) = (stamp, output, Stopwatch.GetTimestamp() + Lifetime)
        End SyncLock
    End Sub

End Class
