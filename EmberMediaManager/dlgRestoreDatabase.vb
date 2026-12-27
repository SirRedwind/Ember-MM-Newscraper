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

Imports EmberAPI

''' <summary>
''' Lets the user choose a backup of the database
''' </summary>
Public Class dlgRestoreDatabase
    Inherits Form

    Private ReadOnly lstBackups As New ListView With {.Dock = DockStyle.Fill, .FullRowSelect = True, .HideSelection = False, .MultiSelect = False, .View = View.Details}
    Private ReadOnly btnRestore As New Button With {.AutoSize = True, .Enabled = False, .Margin = New Padding(3, 8, 3, 3)}
    Private ReadOnly btnContinue As New Button With {.AutoSize = True, .DialogResult = DialogResult.Cancel, .Margin = New Padding(3, 8, 3, 3)}

    Public ReadOnly Property SelectedBackup As DatabaseBackup.Entry
        Get
            Return If(lstBackups.SelectedItems.Count = 0, Nothing, DirectCast(lstBackups.SelectedItems(0).Tag, DatabaseBackup.Entry))
        End Get
    End Property

    Public Sub New(ByVal backups As List(Of DatabaseBackup.Entry), ByVal message As String, ByVal cancelText As String)
        SuspendLayout()
        AutoScaleDimensions = New SizeF(96.0F, 96.0F)
        AutoScaleMode = AutoScaleMode.Dpi
        Font = New Font("Segoe UI", 8.25F)
        ClientSize = New Size(560, 360)
        MinimumSize = New Size(480, 300)
        MaximizeBox = False
        MinimizeBox = False
        ShowIcon = False
        StartPosition = FormStartPosition.CenterScreen
        Text = Master.eLang.GetString(99999, "Restore Database")

        lstBackups.Columns.Add(Master.eLang.GetString(99999, "Backup"), 170)
        lstBackups.Columns.Add(Master.eLang.GetString(99999, "Made"), 170)
        lstBackups.Columns.Add(Master.eLang.GetString(36, "Movies"), 80, HorizontalAlignment.Right)
        lstBackups.Columns.Add(Master.eLang.GetString(653, "TV Shows"), 80, HorizontalAlignment.Right)
        For Each backup In backups
            lstBackups.Items.Add(New ListViewItem({backup.Created.ToString("g"), GetReasonText(backup.Reason), backup.Movies.ToString("N0"), backup.TVShows.ToString("N0")}) With {.Tag = backup})
        Next

        btnRestore.Text = Master.eLang.GetString(99999, "Restore")
        btnContinue.Text = cancelText
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .FlowDirection = FlowDirection.RightToLeft, .Margin = Padding.Empty}
        buttons.Controls.Add(btnContinue)
        buttons.Controls.Add(btnRestore)

        Dim layout As New TableLayoutPanel With {.ColumnCount = 1, .Dock = DockStyle.Fill, .Padding = New Padding(9), .RowCount = 3}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100.0F))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.Controls.Add(New Label With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(3, 0, 3, 9), .Text = message}, 0, 0)
        layout.Controls.Add(lstBackups, 0, 1)
        layout.Controls.Add(buttons, 0, 2)
        Controls.Add(layout)
        CancelButton = btnContinue
        AcceptButton = btnRestore

        AddHandler lstBackups.SelectedIndexChanged, Sub() btnRestore.Enabled = SelectedBackup IsNot Nothing
        AddHandler btnRestore.Click, Sub() DialogResult = DialogResult.OK
        AddHandler Shown, Sub() Activate()
        ResumeLayout(True)
    End Sub

    Private Shared Function GetReasonText(ByVal reason As DatabaseBackup.Reason) As String
        Select Case reason
            Case DatabaseBackup.Reason.BeforeClean
                Return Master.eLang.GetString(99999, "Before cleaning")
            Case DatabaseBackup.Reason.BeforeRestore
                Return Master.eLang.GetString(99999, "Before restoring")
            Case DatabaseBackup.Reason.BeforeRatings
                Return Master.eLang.GetString(99999, "Before updating ratings")
            Case DatabaseBackup.Reason.BeforeIds
                Return Master.eLang.GetString(99999, "Before adding IDs")
            Case DatabaseBackup.Reason.BeforeCollections
                Return Master.eLang.GetString(99999, "Before updating collections")
            Case Else
                Return Master.eLang.GetString(99999, "Daily")
        End Select
    End Function

End Class
