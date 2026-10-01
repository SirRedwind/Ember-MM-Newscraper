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
Imports System.Runtime.InteropServices
Imports System.Threading

Friend NotInheritable Class ShellDirectoryMove

    Private Const FOF_SILENT As UInteger = &H4UI
    Private Const FOF_NOCONFIRMATION As UInteger = &H10UI
    Private Const FOF_NOCONFIRMMKDIR As UInteger = &H200UI
    Private Const FOF_NOERRORUI As UInteger = &H400UI
    Private Const FOFX_EARLYFAILURE As UInteger = &H100000UI
    Private Const ERROR_ALREADY_EXISTS_HRESULT As Integer = -2147024713

    Private Shared ReadOnly CLSID_FileOperation As New Guid("3AD05575-8857-4850-9277-11B85BDB8E09")
    Private Shared ReadOnly IID_IShellItem As New Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")

    Private Sub New()
    End Sub

    Friend Shared Function Move(ByVal sourcePath As String, ByVal destinationPath As String) As ShellDirectoryMoveResult
        Dim result As New ShellDirectoryMoveResult
        Dim normalizedDestinationPath = Path.GetFullPath(destinationPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
        If Directory.Exists(normalizedDestinationPath) OrElse File.Exists(normalizedDestinationPath) Then
            result.QueueHResult = ERROR_ALREADY_EXISTS_HRESULT
            Return result
        End If

        Dim destinationParent = Path.GetDirectoryName(normalizedDestinationPath)
        If String.IsNullOrEmpty(destinationParent) Then
            result.OperationException = New IOException(String.Format("Unable to determine the destination parent for '{0}'.", destinationPath))
            Return result
        End If
        If Not Directory.Exists(destinationParent) Then Directory.CreateDirectory(destinationParent)

        Dim operationThread As New Thread(
            Sub()
                MoveOnStaThread(sourcePath, destinationParent, Path.GetFileName(normalizedDestinationPath), result)
            End Sub)
        operationThread.SetApartmentState(ApartmentState.STA)
        operationThread.Start()
        operationThread.Join()
        Return result
    End Function

    Private Shared Sub MoveOnStaThread(ByVal sourcePath As String,
                                       ByVal destinationParent As String,
                                       ByVal destinationName As String,
                                       ByVal result As ShellDirectoryMoveResult)
        Dim operation As IFileOperation = Nothing
        Dim sourceItem As IShellItem = Nothing
        Dim destinationItem As IShellItem = Nothing

        Try
            operation = DirectCast(Activator.CreateInstance(Type.GetTypeFromCLSID(CLSID_FileOperation)), IFileOperation)
            Dim operationFlags = FOF_SILENT Or FOF_NOCONFIRMATION Or FOF_NOCONFIRMMKDIR Or FOF_NOERRORUI Or FOFX_EARLYFAILURE
            Dim flagsHResult = operation.SetOperationFlags(operationFlags)
            If flagsHResult < 0 Then
                result.OperationException = New ExternalException("IFileOperation.SetOperationFlags failed.", flagsHResult)
                Return
            End If

            sourceItem = CreateShellItem(sourcePath)
            destinationItem = CreateShellItem(destinationParent)
            result.QueueHResult = operation.MoveItem(sourceItem, destinationItem, destinationName, IntPtr.Zero)
            If result.QueueHResult < 0 Then Return

            result.PerformHResult = operation.PerformOperations()
            If result.PerformHResult < 0 Then Return

            result.AbortedQueryHResult = operation.GetAnyOperationsAborted(result.Aborted)
        Catch ex As Exception
            result.OperationException = ex
        Finally
            ReleaseComObject(destinationItem)
            ReleaseComObject(sourceItem)
            ReleaseComObject(operation)
        End Try
    End Sub

    Private Shared Function CreateShellItem(ByVal path As String) As IShellItem
        Dim shellItem As IShellItem = Nothing
        Dim shellItemId = IID_IShellItem
        Dim hResult = SHCreateItemFromParsingName(path, IntPtr.Zero, shellItemId, shellItem)
        If hResult < 0 Then Marshal.ThrowExceptionForHR(hResult)
        Return shellItem
    End Function

    Private Shared Sub ReleaseComObject(ByVal value As Object)
        If value IsNot Nothing AndAlso Marshal.IsComObject(value) Then Marshal.FinalReleaseComObject(value)
    End Sub

    <DllImport("shell32.dll", CharSet:=CharSet.Unicode, PreserveSig:=True)>
    Private Shared Function SHCreateItemFromParsingName(
                                                       <MarshalAs(UnmanagedType.LPWStr)> ByVal path As String,
                                                       ByVal bindingContext As IntPtr,
                                                       ByRef interfaceId As Guid,
                                                       <MarshalAs(UnmanagedType.Interface)> ByRef shellItem As IShellItem) As Integer
    End Function

    <ComImport>
    <Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8")>
    <InterfaceType(ComInterfaceType.InterfaceIsIUnknown)>
    Private Interface IFileOperation
        <PreserveSig> Function Advise(ByVal progressSink As IntPtr, ByRef cookie As UInteger) As Integer
        <PreserveSig> Function Unadvise(ByVal cookie As UInteger) As Integer
        <PreserveSig> Function SetOperationFlags(ByVal operationFlags As UInteger) As Integer
        <PreserveSig> Function SetProgressMessage(<MarshalAs(UnmanagedType.LPWStr)> ByVal message As String) As Integer
        <PreserveSig> Function SetProgressDialog(ByVal progressDialog As IntPtr) As Integer
        <PreserveSig> Function SetProperties(ByVal propertyChangeArray As IntPtr) As Integer
        <PreserveSig> Function SetOwnerWindow(ByVal ownerWindow As UInteger) As Integer
        <PreserveSig> Function ApplyPropertiesToItem(ByVal item As IShellItem) As Integer
        <PreserveSig> Function ApplyPropertiesToItems(ByVal items As IntPtr) As Integer
        <PreserveSig> Function RenameItem(ByVal item As IShellItem, <MarshalAs(UnmanagedType.LPWStr)> ByVal newName As String, ByVal progressSink As IntPtr) As Integer
        <PreserveSig> Function RenameItems(ByVal items As IntPtr, <MarshalAs(UnmanagedType.LPWStr)> ByVal newName As String) As Integer
        <PreserveSig> Function MoveItem(ByVal item As IShellItem,
                                        ByVal destinationFolder As IShellItem,
                                        <MarshalAs(UnmanagedType.LPWStr)> ByVal newName As String,
                                        ByVal progressSink As IntPtr) As Integer
        <PreserveSig> Function MoveItems(ByVal items As IntPtr, ByVal destinationFolder As IShellItem) As Integer
        <PreserveSig> Function CopyItem(ByVal item As IShellItem,
                                        ByVal destinationFolder As IShellItem,
                                        <MarshalAs(UnmanagedType.LPWStr)> ByVal copyName As String,
                                        ByVal progressSink As IntPtr) As Integer
        <PreserveSig> Function CopyItems(ByVal items As IntPtr, ByVal destinationFolder As IShellItem) As Integer
        <PreserveSig> Function DeleteItem(ByVal item As IShellItem, ByVal progressSink As IntPtr) As Integer
        <PreserveSig> Function DeleteItems(ByVal items As IntPtr) As Integer
        <PreserveSig> Function NewItem(ByVal destinationFolder As IShellItem,
                                       ByVal fileAttributes As UInteger,
                                       <MarshalAs(UnmanagedType.LPWStr)> ByVal name As String,
                                       <MarshalAs(UnmanagedType.LPWStr)> ByVal templateName As String,
                                       ByVal progressSink As IntPtr) As Integer
        <PreserveSig> Function PerformOperations() As Integer
        <PreserveSig> Function GetAnyOperationsAborted(<MarshalAs(UnmanagedType.Bool)> ByRef aborted As Boolean) As Integer
    End Interface

    <ComImport>
    <Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")>
    <InterfaceType(ComInterfaceType.InterfaceIsIUnknown)>
    Private Interface IShellItem
        <PreserveSig> Function BindToHandler(ByVal bindingContext As IntPtr, ByRef handlerId As Guid, ByRef interfaceId As Guid, ByRef result As IntPtr) As Integer
        <PreserveSig> Function GetParent(ByRef parent As IShellItem) As Integer
        <PreserveSig> Function GetDisplayName(ByVal displayNameType As UInteger, ByRef name As IntPtr) As Integer
        <PreserveSig> Function GetAttributes(ByVal mask As UInteger, ByRef attributes As UInteger) As Integer
        <PreserveSig> Function Compare(ByVal other As IShellItem, ByVal hint As UInteger, ByRef order As Integer) As Integer
    End Interface
End Class

Friend NotInheritable Class ShellDirectoryMoveResult
    Friend Property QueueHResult As Integer
    Friend Property PerformHResult As Integer
    Friend Property AbortedQueryHResult As Integer
    Friend Property Aborted As Boolean
    Friend Property OperationException As Exception
End Class
