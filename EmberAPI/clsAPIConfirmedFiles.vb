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

Imports System.IO
Imports NLog

''' <summary>
''' File writes that never lose the existing file: new content is staged beside the destination and swapped in once complete.
''' </summary>
Friend NotInheritable Class ConfirmedFiles

    Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()
    Private Shared ReadOnly ImageExtensions As String() = {".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".tbn"}

    Private Sub New()
    End Sub

    Friend Shared Function Matches(ByVal path As String, ByVal content As MemoryStream) As Boolean
        If content.Length = 0 Then Return False
        Try
            Using reader = File.OpenRead(path)
                If reader.Length <> content.Length Then Return False
                Dim expected = content.ToArray()
                Dim buffer(81919) As Byte
                Dim position As Integer = 0
                While position < expected.Length
                    Dim count = reader.Read(buffer, 0, buffer.Length)
                    If count = 0 Then Return False
                    For index = 0 To count - 1
                        If buffer(index) <> expected(position + index) Then Return False
                    Next
                    position += count
                End While
                Return True
            End Using
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
            TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is System.Security.SecurityException
            'An unavailable comparison retains the normal save path and its error handling.
            Return False
        End Try
    End Function

    Friend Shared Function TrySave(ByVal destination As String, ByVal content As MemoryStream) As Boolean
        Dim temporaryPath As String = Nothing
        Try
            If content.Length = 0 OrElse destination.Length > 260 Then
                logger.Warn("[ConfirmedFiles] Write skipped (empty content or excessive path length).")
                Return False
            End If
            temporaryPath = Stage(Path.GetDirectoryName(destination), content)
            If File.Exists(destination) Then
                File.Replace(temporaryPath, destination, Nothing)
            Else
                File.Move(temporaryPath, destination)
            End If
            temporaryPath = Nothing
            Return True
        Catch ex As Exception
            logger.Warn("[ConfirmedFiles] Write failed ({0}).", ex.GetBaseException().GetType().Name)
            Return False
        Finally
            DeleteQuietly(temporaryPath)
        End Try
    End Function
    ''' <summary>
    ''' Writes a complete set of images to a folder. Either all of them are in place afterwards or the folder keeps its previous images.
    ''' </summary>
    ''' <param name="removeOthers">Remove images that are not part of the new set once every new image is in place</param>
    Friend Shared Function TrySaveImageSet(ByVal folder As String, ByVal contents As IDictionary(Of String, MemoryStream), ByVal removeOthers As Boolean) As Boolean
        Dim staged As New Dictionary(Of String, String)
        Dim replaced As New List(Of KeyValuePair(Of String, String))
        Try
            For Each item In contents
                Dim destination = Path.Combine(folder, item.Key)
                If item.Value.Length = 0 OrElse destination.Length > 260 Then Throw New IOException("Empty content or excessive path length")
                If Not Matches(destination, item.Value) Then staged.Add(destination, Stage(folder, item.Value))
            Next
            For Each destination In staged.Keys.ToList()
                Dim backup As String = Nothing
                If File.Exists(destination) Then
                    backup = Path.Combine(folder, Path.GetRandomFileName() & ".tmp")
                    File.Move(destination, backup)
                End If
                replaced.Add(New KeyValuePair(Of String, String)(destination, backup))
                File.Move(staged(destination), destination)
                staged.Remove(destination)
            Next
        Catch ex As Exception
            logger.Warn("[ConfirmedFiles] Image set write failed, previous images are kept ({0}).", ex.GetBaseException().GetType().Name)
            For Each temporaryPath In staged.Values
                DeleteQuietly(temporaryPath)
            Next
            For Each entry In Enumerable.Reverse(replaced)
                Try
                    If File.Exists(entry.Key) Then File.Delete(entry.Key)
                    If entry.Value IsNot Nothing Then File.Move(entry.Value, entry.Key)
                Catch restoreError As Exception
                    logger.Error(restoreError, "[ConfirmedFiles] Previous image could not be restored from its .tmp copy.")
                End Try
            Next
            Return False
        End Try

        For Each entry In replaced
            DeleteQuietly(entry.Value)
        Next
        If removeOthers Then DeleteImagesExcept(folder, contents.Keys)
        Return True
    End Function

    Friend Shared Sub DeleteImagesExcept(ByVal folder As String, ByVal names As IEnumerable(Of String))
        Dim keep As New HashSet(Of String)(names, StringComparer.OrdinalIgnoreCase)
        Try
            If Not Directory.Exists(folder) Then Return
            For Each existing In Directory.GetFiles(folder)
                If ImageExtensions.Contains(Path.GetExtension(existing).ToLowerInvariant()) AndAlso Not keep.Contains(Path.GetFileName(existing)) Then
                    DeleteQuietly(existing)
                End If
            Next
        Catch ex As Exception
            logger.Warn("[ConfirmedFiles] Obsolete image cleanup failed ({0}).", ex.GetBaseException().GetType().Name)
        End Try
    End Sub
    ''' <summary>
    ''' Decides which stored path survives a failed download or write.
    ''' </summary>
    ''' <returns>The stored path unless its folder is reachable and the file is gone</returns>
    Friend Shared Function RetainedPath(ByVal storedPath As String) As String
        If String.IsNullOrEmpty(storedPath) OrElse File.Exists(storedPath) OrElse Not FolderIsReachable(storedPath) Then Return storedPath
        Return String.Empty
    End Function

    Friend Shared Function FolderIsReachable(ByVal filePath As String) As Boolean
        Try
            Return Directory.Exists(Path.GetDirectoryName(filePath))
        Catch ex As Exception When TypeOf ex Is ArgumentException OrElse TypeOf ex Is PathTooLongException
            Return True
        End Try
    End Function

    Private Shared Function Stage(ByVal folder As String, ByVal content As MemoryStream) As String
        Directory.CreateDirectory(folder)
        Dim temporaryPath = Path.Combine(folder, Path.GetRandomFileName() & ".tmp")
        Dim created As Boolean = False
        Try
            Using output As New FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write, FileShare.None)
                created = True
                content.WriteTo(output)
                output.Flush()
            End Using
        Catch
            If created Then DeleteQuietly(temporaryPath)
            Throw
        End Try
        Return temporaryPath
    End Function

    Private Shared Sub DeleteQuietly(ByVal path As String)
        If String.IsNullOrEmpty(path) Then Return
        Try
            File.SetAttributes(path, FileAttributes.Normal)
            File.Delete(path)
        Catch ex As Exception
            logger.Warn("[ConfirmedFiles] File cleanup failed ({0}).", ex.GetBaseException().GetType().Name)
        End Try
    End Sub

End Class
