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

Imports System.Runtime.InteropServices

''' <summary>
''' Windows allows about 260 characters in a path, unless a program and a Windows setting both ask for more. Ember asks for more in its manifest.
''' </summary>
Public NotInheritable Class LongPaths

    Private Const MaxFile As Integer = 259
    Private Const MaxFolder As Integer = 247

    Private Shared _allowed As Boolean?

    Private Sub New()
    End Sub

    <DllImport("ntdll.dll", ExactSpelling:=True)>
    Private Shared Function RtlAreLongPathsEnabled() As Byte
    End Function
    ''' <summary>
    ''' True if this program can use long paths on this computer
    ''' </summary>
    Public Shared ReadOnly Property Allowed As Boolean
        Get
            If Not _allowed.HasValue Then
                Try
                    _allowed = Not RtlAreLongPathsEnabled() = 0
                Catch ex As EntryPointNotFoundException
                    'Windows before version 1607
                    _allowed = False
                End Try
            End If
            Return _allowed.Value
        End Get
    End Property

    Public Shared Function IsBlocked(ByVal path As String, ByVal isFolder As Boolean) As Boolean
        Return path IsNot Nothing AndAlso path.Length > If(isFolder, MaxFolder, MaxFile) AndAlso Not Allowed
    End Function
    ''' <summary>
    ''' MediaInfo does not ask Windows for long paths, but it accepts them in the notation that has no limit
    ''' </summary>
    Friend Shared Function ForTool(ByVal path As String) As String
        If path Is Nothing OrElse path.Length <= MaxFile OrElse path.StartsWith("\\?\", StringComparison.Ordinal) Then Return path
        Return If(path.StartsWith("\\", StringComparison.Ordinal), String.Concat("\\?\UNC\", path.Substring(2)), String.Concat("\\?\", path))
    End Function

End Class
