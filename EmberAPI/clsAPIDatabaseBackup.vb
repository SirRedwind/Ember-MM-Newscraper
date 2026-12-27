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

Imports System.Data.SQLite
Imports System.Globalization
Imports System.IO
Imports System.Text.RegularExpressions
Imports NLog

''' <summary>
''' Copies of the Ember database, kept in the folder "Backups" beside it
''' </summary>
Public NotInheritable Class DatabaseBackup

    Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()

    Private Const DailyCopies As Integer = 7
    Private Const MonthlyCopies As Integer = 3
    Private Const OtherCopies As Integer = 3
    Private Const DateFormat As String = "yyyyMMdd-HHmmss"

    Public Enum Reason
        Daily
        BeforeClean
        BeforeRestore
        BeforeRatings
        BeforeIds
        BeforeCollections
    End Enum

    Public Class Entry
        Public Property Path As String
        Public Property Created As Date
        Public Property Reason As Reason
        Public Property Movies As Long
        Public Property TVShows As Long
    End Class

    Private Sub New()
    End Sub

    ''' <summary>
    ''' Creates the backup of today if there is none yet
    ''' </summary>
    Public Shared Sub CreateDaily(ByVal connection As SQLiteConnection, ByVal databaseFile As String)
        If Files(databaseFile).Any(Function(f) f.Reason = Reason.Daily AndAlso f.Created.Date = Date.Today) Then Return
        Create(connection, databaseFile, Reason.Daily)
    End Sub

    ''' <summary>
    ''' Copies the open database, checks the copy and removes copies that are no longer needed. An empty library is not
    ''' copied, so that it can never replace the copies of a filled one.
    ''' </summary>
    ''' <exception cref="DatabaseBackupException">There is no usable copy. Existing copies have not been changed.</exception>
    Public Shared Sub Create(ByVal connection As SQLiteConnection, ByVal databaseFile As String, ByVal reason As Reason)
        Dim temporaryFile As String = Path.Combine(Folder(databaseFile), "backup.tmp")
        Try
            If Count(connection, "movie") + Count(connection, "tvshow") = 0 Then Return
            Directory.CreateDirectory(Folder(databaseFile))
            File.Delete(temporaryFile)
            Using copy As New SQLiteConnection(ConnectionString(temporaryFile, False))
                copy.Open()
                connection.BackupDatabase(copy, "main", "main", -1, Nothing, 0)
                If IsDamaged(copy) Then Throw New InvalidDataException("The database is damaged.")
            End Using
            Dim backupFile As String = NewFileName(databaseFile, reason)
            File.Move(temporaryFile, backupFile)
            logger.Info(String.Format("[DatabaseBackup] Created ""{0}""", backupFile))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
            TypeOf ex Is SQLiteException OrElse TypeOf ex Is InvalidDataException
            Try
                File.Delete(temporaryFile)
            Catch deleteError As Exception When TypeOf deleteError Is IOException OrElse TypeOf deleteError Is UnauthorizedAccessException
            End Try
            Throw New DatabaseBackupException(ex.Message, ex)
        End Try
        RemoveOld(databaseFile, reason)
    End Sub

    ''' <summary>
    ''' All usable copies for the current database version, newest first
    ''' </summary>
    Public Shared Function List(ByVal databaseFile As String) As List(Of Entry)
        Dim usable As New List(Of Entry)
        For Each entry In Files(databaseFile)
            Try
                Using connection As New SQLiteConnection(ConnectionString(entry.Path, True))
                    connection.Open()
                    entry.Movies = Count(connection, "movie")
                    entry.TVShows = Count(connection, "tvshow")
                End Using
                usable.Add(entry)
            Catch ex As SQLiteException
                logger.Warn(String.Format("[DatabaseBackup] ""{0}"" can not be read: {1}", entry.Path, ex.Message))
            End Try
        Next
        Return usable
    End Function

    ''' <summary>
    ''' Prepares a copy to replace the database the next time it is opened
    ''' </summary>
    Public Shared Sub RequestRestore(ByVal backupFile As String, ByVal databaseFile As String)
        Dim temporaryFile As String = String.Concat(databaseFile, ".restore_tmp")
        Try
            File.Copy(backupFile, temporaryFile, True)
            Using connection As New SQLiteConnection(ConnectionString(temporaryFile, True))
                connection.Open()
                If IsDamaged(connection) Then Throw New InvalidDataException("This backup is damaged.")
            End Using
            File.Delete(PendingFile(databaseFile))
            File.Move(temporaryFile, PendingFile(databaseFile))
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
            TypeOf ex Is SQLiteException OrElse TypeOf ex Is InvalidDataException
            Throw New DatabaseBackupException(ex.Message, ex)
        End Try
    End Sub

    ''' <summary>
    ''' Replaces the closed database with the copy chosen before. The replaced database is kept as a backup.
    ''' </summary>
    ''' <returns>False if no copy has been chosen</returns>
    ''' <exception cref="DatabaseBackupException">The database has not been replaced</exception>
    Public Shared Function ApplyRestore(ByVal databaseFile As String) As Boolean
        Dim pending As String = PendingFile(databaseFile)
        If Not File.Exists(pending) Then Return False
        Dim replaced As String = String.Empty
        Try
            Directory.CreateDirectory(Folder(databaseFile))
            If File.Exists(databaseFile) Then
                Dim target As String = NewFileName(databaseFile, Reason.BeforeRestore)
                'a journal left beside the restored database would damage it, so it leaves first
                If File.Exists(databaseFile & "-journal") Then Move(databaseFile & "-journal", target & "-journal")
                Move(databaseFile, target)
                replaced = target
            End If
            Move(pending, databaseFile)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Try
                If Not String.IsNullOrEmpty(replaced) AndAlso Not File.Exists(databaseFile) Then File.Move(replaced, databaseFile)
                If File.Exists(databaseFile) Then File.Delete(pending)
            Catch undoError As Exception When TypeOf undoError Is IOException OrElse TypeOf undoError Is UnauthorizedAccessException
                logger.Error(undoError, "[DatabaseBackup] The replaced database could not be put back")
            End Try
            Throw New DatabaseBackupException(ex.Message, ex)
        End Try
        logger.Info("[DatabaseBackup] Database restored")
        RemoveOld(databaseFile, Reason.BeforeRestore)
        Return True
    End Function

    ''' <summary>
    ''' True only if SQLite reports damaged content, not if the database is busy or can not be reached
    ''' </summary>
    Public Shared Function IsDamaged(ByVal connection As SQLiteConnection) As Boolean
        Try
            Using command As SQLiteCommand = connection.CreateCommand()
                command.CommandText = "PRAGMA quick_check(1);"
                Return Not String.Equals(Convert.ToString(command.ExecuteScalar()), "ok", StringComparison.OrdinalIgnoreCase)
            End Using
        Catch ex As SQLiteException When ex.ResultCode = SQLiteErrorCode.Corrupt OrElse ex.ResultCode = SQLiteErrorCode.NotADb
            Return True
        End Try
    End Function

    Private Shared Function Folder(ByVal databaseFile As String) As String
        Return Path.Combine(Path.GetDirectoryName(databaseFile), "Backups")
    End Function

    Private Shared Function PendingFile(ByVal databaseFile As String) As String
        Return String.Concat(databaseFile, ".restore")
    End Function

    Private Shared Function ConnectionString(ByVal databaseFile As String, ByVal isReadOnly As Boolean) As String
        Return String.Format("Data Source=""{0}"";Version=3;Pooling=False;Read Only={1}", databaseFile, isReadOnly)
    End Function

    Private Shared Function Count(ByVal connection As SQLiteConnection, ByVal table As String) As Long
        Using command As SQLiteCommand = connection.CreateCommand()
            command.CommandText = String.Format("SELECT COUNT(*) FROM {0};", table)
            Return Convert.ToInt64(command.ExecuteScalar())
        End Using
    End Function

    Private Shared Function NewFileName(ByVal databaseFile As String, ByVal reason As Reason) As String
        Dim created As Date = Date.Now
        Dim fileName As String
        Do
            fileName = Path.Combine(Folder(databaseFile), String.Format("{0}_{1}_{2}.emm", Path.GetFileNameWithoutExtension(databaseFile),
                                                                        created.ToString(DateFormat, CultureInfo.InvariantCulture), reason))
            created = created.AddSeconds(1)
        Loop While File.Exists(fileName)
        Return fileName
    End Function

    ''' <summary>
    ''' Only files named by this class, newest first
    ''' </summary>
    Private Shared Function Files(ByVal databaseFile As String) As List(Of Entry)
        Dim entries As New List(Of Entry)
        If Not Directory.Exists(Folder(databaseFile)) Then Return entries
        Dim pattern As String = String.Format("^{0}_(\d{{8}}-\d{{6}})_([A-Za-z]+)\.emm$", Regex.Escape(Path.GetFileNameWithoutExtension(databaseFile)))
        For Each fileName In Directory.GetFiles(Folder(databaseFile), "*.emm")
            Dim match As Match = Regex.Match(Path.GetFileName(fileName), pattern, RegexOptions.IgnoreCase)
            Dim created As Date
            Dim reason As Reason
            If match.Success AndAlso [Enum].TryParse(match.Groups(2).Value, True, reason) AndAlso
                Date.TryParseExact(match.Groups(1).Value, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, created) Then
                entries.Add(New Entry With {.Path = fileName, .Created = created, .Reason = reason})
            End If
        Next
        Return entries.OrderByDescending(Function(f) f.Created).ToList
    End Function

    ''' <summary>
    ''' Closing the application may still be in progress when it is restarted
    ''' </summary>
    Private Shared Sub Move(ByVal source As String, ByVal target As String)
        Dim attempt As Integer = 0
        Do
            Try
                File.Move(source, target)
                Return
            Catch ex As IOException When attempt < 20
                attempt += 1
                Threading.Thread.Sleep(250)
            End Try
        Loop
    End Sub

    Private Shared Sub RemoveOld(ByVal databaseFile As String, ByVal reason As Reason)
        Try
            Dim entries = Files(databaseFile).Where(Function(f) f.Reason = reason).ToList
            Dim keep = entries.Take(If(reason = Reason.Daily, DailyCopies, OtherCopies)).ToList
            'the first copy of each month helps if a loss is noticed late
            If reason = Reason.Daily Then keep.AddRange(entries.GroupBy(Function(f) f.Created.ToString("yyyyMM", CultureInfo.InvariantCulture)).Take(MonthlyCopies).Select(Function(g) g.Last()))
            For Each entry In entries.Except(keep)
                File.Delete(entry.Path)
                File.Delete(entry.Path & "-journal")
            Next
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            logger.Warn(String.Format("[DatabaseBackup] An old backup could not be removed: {0}", ex.Message))
        End Try
    End Sub

End Class

Public Class DatabaseBackupException
    Inherits Exception

    Public Sub New(ByVal message As String, ByVal innerException As Exception)
        MyBase.New(message, innerException)
    End Sub

End Class
