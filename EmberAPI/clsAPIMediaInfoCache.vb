Imports System.Diagnostics
Imports System.Data.SQLite
Imports System.Globalization
Imports System.IO
Imports System.Runtime.InteropServices
Imports System.Security.Cryptography
Imports System.Text
Imports Microsoft.Win32.SafeHandles
Imports NLog

Friend NotInheritable Class MediaInfoCache

    Private Const Capacity As Integer = 512
    Private Const PersistentCapacity As Integer = 4096
    Private Const MaxOutputLength As Integer = 65536
    Private Const CacheName As String = "MediaInfoCache-v1.db"
    Private Shared ReadOnly Lifetime As Long = 15L * 60 * Stopwatch.Frequency
    Private Shared ReadOnly PersistentLifetime As TimeSpan = TimeSpan.FromDays(30)
    Private Shared ReadOnly Entries As New Dictionary(Of (Profile As String, Parser As String, Path As String), (Stamp As FileStamp, Output As String, Expires As Long))
    Private Shared ReadOnly ParserGate As New Object
    Private Shared ReadOnly UnavailableStores As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
    Private Shared ReadOnly Logger As Logger = LogManager.GetCurrentClassLogger()
    Private Shared _parserStamp As FileStamp?
    Private Shared _parserIdentity As String

    Friend Structure CacheScope
        Friend DatabasePath As String
        Friend ParserIdentity As String
    End Structure

    Friend Structure FileStamp
        Friend Identity As (Volume As UInteger, FileHigh As UInteger, FileLow As UInteger)
        Friend Size As (High As UInteger, Low As UInteger)
        Friend Times As (Created As Long, Written As Long, Changed As Long)

        Friend Function PersistentKey() As String
            Return String.Format(CultureInfo.InvariantCulture, "{0:X8}:{1:X8}:{2:X8}:{3:X8}:{4:X8}:{5:X16}:{6:X16}:{7:X16}",
                                 Identity.Volume, Identity.FileHigh, Identity.FileLow, Size.High, Size.Low,
                                 Times.Created, Times.Written, Times.Changed)
        End Function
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

    Private Shared Function DatabasePath() As String
        If String.IsNullOrWhiteSpace(Master.SettingsPath) Then Return Nothing
        Return Path.Combine(Path.GetFullPath(Master.SettingsPath), CacheName)
    End Function

    Friend Shared Function GetScope() As CacheScope?
        Try
            Dim cachePath = DatabasePath()
            If cachePath Is Nothing Then Return Nothing
            Dim executable = MediaInfoProcessRunner.ExecutablePath
            Dim stamp = ReadStamp(executable)
            If Not stamp.HasValue Then Return Nothing
            SyncLock ParserGate
                If Not _parserStamp.HasValue OrElse Not _parserStamp.Value.Equals(stamp.Value) Then
                    Dim identity As String
                    Using stream = File.OpenRead(executable), digest = SHA256.Create()
                        identity = Convert.ToBase64String(digest.ComputeHash(stream))
                    End Using
                    Dim verified = ReadStamp(executable)
                    If Not verified.HasValue OrElse Not verified.Value.Equals(stamp.Value) Then Return Nothing
                    _parserStamp = stamp
                    _parserIdentity = identity
                End If
                Return New CacheScope With {.DatabasePath = cachePath, .ParserIdentity = _parserIdentity}
            End SyncLock
        Catch ex As Exception
            Return Nothing
        End Try
    End Function

    Friend Shared Function TryGetOutput(path As String, stamp As FileStamp?, force As Boolean, scope As CacheScope?) As String
        If force OrElse Not stamp.HasValue Then
            Forget(path)
            Return Nothing
        End If
        If Not scope.HasValue Then Return Nothing

        Dim current = scope.Value
        Dim key = (current.DatabasePath, current.ParserIdentity, path)
        SyncLock Entries
            Dim entry As (Stamp As FileStamp, Output As String, Expires As Long) = Nothing
            If Entries.TryGetValue(key, entry) Then
                If entry.Expires > Stopwatch.GetTimestamp() AndAlso entry.Stamp.Equals(stamp.Value) Then Return entry.Output
                Entries.Remove(key)
            End If
            Dim output = ReadPersistent(current, path, stamp.Value)
            If output IsNot Nothing Then StoreMemory(key, stamp.Value, output)
            Return output
        End SyncLock
    End Function

    Friend Shared Sub Forget(path As String)
        Dim cachePath As String
        Try
            cachePath = DatabasePath()
        Catch ex As Exception
            Return
        End Try
        If cachePath Is Nothing Then Return
        SyncLock Entries
            For Each key In Entries.Keys.Where(Function(entry) entry.Profile = cachePath AndAlso entry.Path = path).ToArray()
                Entries.Remove(key)
            Next
            If UnavailableStores.Contains(cachePath) OrElse Not File.Exists(cachePath) Then Return
            Try
                Using connection = OpenStore(cachePath, False)
                    DeleteEntry(connection, path)
                End Using
            Catch ex As Exception
                ReportUnavailable(cachePath, ex)
            End Try
        End SyncLock
    End Sub

    Friend Shared Sub Store(path As String, stamp As FileStamp, output As String, scope As CacheScope?)
        If Not scope.HasValue OrElse output.Length > MaxOutputLength Then Return
        Dim current = GetScope()
        If Not current.HasValue OrElse Not current.Value.Equals(scope.Value) Then Return
        Dim value = scope.Value
        SyncLock Entries
            StoreMemory((value.DatabasePath, value.ParserIdentity, path), stamp, output)
            If Encoding.UTF8.GetByteCount(output) <= MaxOutputLength Then StorePersistent(value, path, stamp, output)
        End SyncLock
    End Sub

    Private Shared Sub StoreMemory(key As (Profile As String, Parser As String, Path As String), stamp As FileStamp, output As String)
        If Entries.Count >= Capacity AndAlso Not Entries.ContainsKey(key) Then
            Entries.Remove(Entries.OrderBy(Function(entry) entry.Value.Expires).First().Key)
        End If
        Entries(key) = (stamp, output, Stopwatch.GetTimestamp() + Lifetime)
    End Sub

    Private Shared Function OpenStore(cachePath As String, create As Boolean) As SQLiteConnection
        Dim settings As New SQLiteConnectionStringBuilder With {.DataSource = cachePath, .FailIfMissing = Not create,
            .Pooling = False, .DefaultTimeout = 1}
        Dim connection As New SQLiteConnection(settings.ConnectionString)
        Try
            connection.Open()
            Using command = connection.CreateCommand()
                command.CommandText = "CREATE TABLE IF NOT EXISTS entries (media_path TEXT PRIMARY KEY, parser TEXT NOT NULL, stamp TEXT NOT NULL, saved_utc INTEGER NOT NULL, output TEXT NOT NULL);" &
                    "CREATE INDEX IF NOT EXISTS entries_saved ON entries(saved_utc);"
                command.ExecuteNonQuery()
            End Using
            Return connection
        Catch
            connection.Dispose()
            Throw
        End Try
    End Function

    Private Shared Function ReadPersistent(scope As CacheScope, path As String, stamp As FileStamp) As String
        If UnavailableStores.Contains(scope.DatabasePath) OrElse Not File.Exists(scope.DatabasePath) Then Return Nothing
        Try
            Using connection = OpenStore(scope.DatabasePath, False)
                Using command = connection.CreateCommand()
                    command.CommandText = "SELECT parser, stamp, saved_utc, CASE WHEN length(CAST(output AS BLOB)) <= @maximum THEN output END FROM entries WHERE media_path=@path;"
                    command.Parameters.AddWithValue("@path", path)
                    command.Parameters.AddWithValue("@maximum", MaxOutputLength)
                    Using reader = command.ExecuteReader()
                        If Not reader.Read() Then Return Nothing
                        Dim now = DateTime.UtcNow
                        Dim saved = reader.GetInt64(2)
                        If reader.GetString(0) = scope.ParserIdentity AndAlso reader.GetString(1) = stamp.PersistentKey() AndAlso
                            saved > now.Subtract(PersistentLifetime).Ticks AndAlso saved <= now.Ticks AndAlso Not reader.IsDBNull(3) Then
                            Dim output = reader.GetString(3)
                            If output.Length > 0 AndAlso output.Length <= MaxOutputLength Then Return output
                        End If
                    End Using
                End Using
                DeleteEntry(connection, path)
            End Using
        Catch ex As Exception
            ReportUnavailable(scope.DatabasePath, ex)
        End Try
        Return Nothing
    End Function

    Private Shared Sub DeleteEntry(connection As SQLiteConnection, path As String)
        Using command = connection.CreateCommand()
            command.CommandText = "DELETE FROM entries WHERE media_path=@path;"
            command.Parameters.AddWithValue("@path", path)
            command.ExecuteNonQuery()
        End Using
    End Sub

    Private Shared Sub StorePersistent(scope As CacheScope, path As String, stamp As FileStamp, output As String)
        If UnavailableStores.Contains(scope.DatabasePath) Then Return
        Try
            Directory.CreateDirectory(IO.Path.GetDirectoryName(scope.DatabasePath))
            Using connection = OpenStore(scope.DatabasePath, True)
                Using transaction = connection.BeginTransaction(), command = connection.CreateCommand()
                    command.Transaction = transaction
                    Dim now = DateTime.UtcNow
                    command.CommandText = "INSERT OR REPLACE INTO entries (media_path, parser, stamp, saved_utc, output) VALUES (@path,@parser,@stamp,@now,@output);" &
                        "DELETE FROM entries WHERE saved_utc <= @cutoff OR saved_utc > @now OR parser <> @parser;" &
                        "DELETE FROM entries WHERE media_path IN (SELECT media_path FROM entries ORDER BY saved_utc DESC, media_path LIMIT -1 OFFSET @capacity);"
                    command.Parameters.AddWithValue("@path", path)
                    command.Parameters.AddWithValue("@parser", scope.ParserIdentity)
                    command.Parameters.AddWithValue("@stamp", stamp.PersistentKey())
                    command.Parameters.AddWithValue("@now", now.Ticks)
                    command.Parameters.AddWithValue("@output", output)
                    command.Parameters.AddWithValue("@cutoff", now.Subtract(PersistentLifetime).Ticks)
                    command.Parameters.AddWithValue("@capacity", PersistentCapacity)
                    command.ExecuteNonQuery()
                    transaction.Commit()
                End Using
            End Using
        Catch ex As Exception
            ReportUnavailable(scope.DatabasePath, ex)
        End Try
    End Sub

    Private Shared Sub ReportUnavailable(cachePath As String, ex As Exception)
        Dim databaseError = TryCast(ex, SQLiteException)
        If databaseError IsNot Nothing AndAlso (databaseError.ResultCode = SQLiteErrorCode.Corrupt OrElse databaseError.ResultCode = SQLiteErrorCode.NotADb) Then
            'This is disposable cache data. Preserve one invalid copy and let a subsequent scan rebuild it.
            Try
                Dim invalidPath = cachePath & ".invalid"
                If Not File.Exists(invalidPath) AndAlso Not File.Exists(cachePath & "-journal") AndAlso
                    Not File.Exists(cachePath & "-wal") AndAlso Not File.Exists(cachePath & "-shm") Then
                    File.Move(cachePath, invalidPath)
                    Logger.Warn("[MediaInfo] Invalid persistent cache preserved; normal scanning will rebuild the cache.")
                    Return
                End If
            Catch exMove As IOException
            Catch exMove As UnauthorizedAccessException
            End Try
        End If
        If UnavailableStores.Add(cachePath) Then
            Logger.Warn("[MediaInfo] Persistent cache unavailable ({0}); existing process cache and normal scans continue.", ex.GetBaseException().GetType().Name)
        End If
    End Sub

End Class
