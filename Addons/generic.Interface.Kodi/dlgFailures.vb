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

Imports System.Drawing
Imports System.Windows.Forms
Imports EmberAPI

''' <summary>
''' Lists everything that could not be updated in Kodi. It stays open until the user closes it.
''' </summary>
Friend Class dlgFailures
    Inherits Form

    Friend Event TryAgain(ByVal tasks As IEnumerable(Of Object))

    'a text box, so that the text can be selected and copied
    Private ReadOnly txtReason As New TextBox With {
        .BorderStyle = BorderStyle.None, .Dock = DockStyle.Bottom, .Height = 62, .Multiline = True, .ReadOnly = True, .TabStop = False}
    Private ReadOnly lvFailures As New ListView With {
        .Dock = DockStyle.Fill, .FullRowSelect = True, .HeaderStyle = ColumnHeaderStyle.Nonclickable, .MultiSelect = False, .ShowItemToolTips = True, .View = View.Details}

    Friend Sub New()
        AutoScaleDimensions = New SizeF(96.0F, 96.0F)
        AutoScaleMode = AutoScaleMode.Dpi
        Font = New Font("Segoe UI", 8.25F)
        ClientSize = New Size(760, 380)
        MinimumSize = New Size(480, 280)
        MaximizeBox = False
        MinimizeBox = False
        Padding = New Padding(10)
        ShowIcon = False
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        Text = Master.eLang.GetString(1422, "Kodi Interface")

        Dim lblInfo As New Label With {
            .AutoSize = True, .Dock = DockStyle.Top, .MaximumSize = New Size(740, 0), .Padding = New Padding(0, 0, 0, 8),
            .Text = Master.eLang.GetString(99999, "These items were not updated in Kodi. They are saved in Ember. Select one to see the whole reason.")}
        Dim btnClose As New Button With {.AutoSize = True, .Text = Master.eLang.GetString(19, "Close")}
        Dim btnTryAgain As New Button With {.AutoSize = True, .Text = Master.eLang.GetString(99999, "Try Again")}
        Dim btnCopy As New Button With {.AutoSize = True, .Text = Master.eLang.GetString(99999, "Copy List")}
        Dim pnlButtons As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Bottom, .FlowDirection = FlowDirection.RightToLeft, .Padding = New Padding(0, 8, 0, 0)}
        pnlButtons.Controls.AddRange({btnClose, btnTryAgain, btnCopy})
        lvFailures.Columns.Add("Kodi", 100)
        lvFailures.Columns.Add(Master.eLang.GetString(99999, "Item"), 230)
        lvFailures.Columns.Add(Master.eLang.GetString(99999, "Reason"), 385)
        Controls.AddRange({lvFailures, lblInfo, txtReason, pnlButtons})
        CancelButton = btnClose

        AddHandler btnClose.Click, Sub() Close()
        AddHandler lvFailures.SelectedIndexChanged, Sub() txtReason.Text = If(lvFailures.SelectedItems.Count = 0, String.Empty, lvFailures.SelectedItems(0).SubItems(2).Text)
        AddHandler btnCopy.Click,
            Sub()
                Try
                    Clipboard.SetText(String.Join(Environment.NewLine, lvFailures.Items.Cast(Of ListViewItem).
                                                  Select(Function(f) String.Join(Microsoft.VisualBasic.vbTab, f.SubItems.Cast(Of ListViewItem.ListViewSubItem).Select(Function(s) s.Text)))))
                Catch ex As Runtime.InteropServices.ExternalException
                    'another program is using the clipboard
                    MessageBox.Show(Me, Master.eLang.GetString(99999, "The list could not be copied, because another program is using the clipboard. Try again."), Text, MessageBoxButtons.OK, MessageBoxIcon.Warning)
                End Try
            End Sub
        AddHandler btnTryAgain.Click,
            Sub()
                Dim tasks = lvFailures.Items.Cast(Of ListViewItem).Select(Function(f) f.Tag).ToList
                Close()
                RaiseEvent TryAgain(tasks)
            End Sub
    End Sub

    Friend Sub AddFailure(ByVal host As String, ByVal name As String, ByVal reason As String, ByVal task As Object)
        For Each known In lvFailures.Items.Cast(Of ListViewItem).Where(Function(f) f.Text = host AndAlso f.SubItems(1).Text = name).ToList
            known.Remove()
        Next
        lvFailures.Items.Add(New ListViewItem({host, name, reason}) With {.Tag = task, .ToolTipText = String.Concat(name, Environment.NewLine, reason)})
        If lvFailures.SelectedItems.Count = 0 Then lvFailures.Items(0).Selected = True
    End Sub

    Protected Overrides ReadOnly Property ShowWithoutActivation As Boolean
        Get
            'it must not take the focus while the user is typing
            Return True
        End Get
    End Property

End Class
