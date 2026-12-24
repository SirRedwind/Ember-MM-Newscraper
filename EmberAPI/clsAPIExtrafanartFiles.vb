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
Imports System.Text.RegularExpressions
Imports NLog

''' <summary>
''' Location of the extrafanarts of a movie or tv show. It is either the folder "extrafanart" or the beginning of numbered files
''' beside the media, like "C:\Movies\Name-fanart" for "Name-fanart1.jpg", "Name-fanart2.jpg", ... Current Kodi versions only read the numbered files.
''' The folder of numbered files is shared with other files, so only files that match the name and a number are ever touched.
''' </summary>
Public NotInheritable Class ExtrafanartFiles

    Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()
    Private Const FolderName As String = "extrafanart"

    Private Sub New()
    End Sub

    Public Shared Function IsNumbered(ByVal location As String) As Boolean
        If String.IsNullOrEmpty(location) Then Return False
        Dim name = location.Substring(location.LastIndexOf(Path.DirectorySeparatorChar) + 1)
        Return name.EndsWith("fanart", StringComparison.OrdinalIgnoreCase) AndAlso Not name.Equals(FolderName, StringComparison.OrdinalIgnoreCase)
    End Function

    Public Shared Function GetFiles(ByVal location As String) As List(Of String)
        Try
            If String.IsNullOrEmpty(location) Then Return New List(Of String)
            If Not IsNumbered(location) Then
                Return If(Directory.Exists(location), Directory.GetFiles(location, "*.jpg").ToList(), New List(Of String))
            End If
            Dim folder = Path.GetDirectoryName(location)
            If Not Directory.Exists(folder) Then Return New List(Of String)
            Return Directory.GetFiles(folder, "*.jpg").Where(Function(f) GetNumber(location, f) >= 0).OrderBy(Function(f) GetNumber(location, f)).ToList()
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException
            logger.Error(ex, String.Format("[ExtrafanartFiles] ""{0}"" could not be read", location))
            Return New List(Of String)
        End Try
    End Function

    ''' <returns>Number of the file or -1 if it is not one of the numbered files of this location</returns>
    Friend Shared Function GetNumber(ByVal location As String, ByVal filePath As String) As Integer
        If Not String.Equals(Path.GetDirectoryName(filePath), Path.GetDirectoryName(location), StringComparison.OrdinalIgnoreCase) Then Return -1
        Dim match = Regex.Match(Path.GetFileName(filePath), String.Concat("^", Regex.Escape(Path.GetFileName(location)), "(\d{1,4})\.jpg$"), RegexOptions.IgnoreCase)
        Return If(match.Success, Integer.Parse(match.Groups(1).Value), -1)
    End Function

    ''' <summary>
    ''' Location after the files have been renamed
    ''' </summary>
    Public Shared Function GetRenamedLocation(ByVal location As String, ByVal newFilePath As String) As String
        If Not IsNumbered(location) OrElse String.IsNullOrEmpty(newFilePath) Then Return location
        Dim match = Regex.Match(newFilePath, "^(.*fanart)\d{1,4}\.jpg$", RegexOptions.IgnoreCase)
        Return If(match.Success, match.Groups(1).Value, location)
    End Function

    ''' <summary>
    ''' The folder "extrafanart" that has been used before the numbered files
    ''' </summary>
    Public Shared Function GetFolder(ByVal location As String) As String
        Return If(IsNumbered(location), Path.Combine(Path.GetDirectoryName(location), FolderName), location)
    End Function

    Friend Shared Sub Delete(ByVal location As String)
        If IsNumbered(location) Then
            DeleteExcept(location, New List(Of String))
            location = GetFolder(location)
        End If
        If Directory.Exists(location) Then FileUtils.Delete.DeleteDirectory(location)
    End Sub

    ''' <summary>
    ''' Delete the numbered files that are not in the list of names
    ''' </summary>
    Friend Shared Sub DeleteExcept(ByVal location As String, ByVal names As IEnumerable(Of String))
        If Not IsNumbered(location) Then Return
        For Each existing In GetFiles(location).Where(Function(f) Not names.Contains(Path.GetFileName(f), StringComparer.OrdinalIgnoreCase))
            Try
                File.Delete(existing)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                logger.Warn(ex, String.Format("[ExtrafanartFiles] ""{0}"" could not be deleted", existing))
            End Try
        Next
    End Sub

End Class
