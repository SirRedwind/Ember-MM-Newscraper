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
Imports System.IO

''' <summary>
''' Lists the errors of this session
''' </summary>
Public Class dlgErrorViewer
    Inherits Form

    Private ReadOnly lvErrors As New ListView With {
        .Dock = DockStyle.Fill, .FullRowSelect = True, .HeaderStyle = ColumnHeaderStyle.Nonclickable, .HideSelection = False, .MultiSelect = False, .ShowItemToolTips = True, .View = View.Details}
    Private ReadOnly txtDetails As New TextBox With {.Dock = DockStyle.Fill, .BackColor = SystemColors.Window, .Multiline = True, .ReadOnly = True, .ScrollBars = ScrollBars.Both, .WordWrap = False}

    Public Sub New()
        SuspendLayout()
        AutoScaleDimensions = New SizeF(96.0F, 96.0F)
        AutoScaleMode = AutoScaleMode.Dpi
        Font = New Font("Segoe UI", 8.25F)
        ClientSize = New Size(760, 440)
        MinimumSize = New Size(520, 320)
        MaximizeBox = False
        MinimizeBox = False
        ShowIcon = False
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        Text = Master.eLang.GetString(99999, "Errors Since Ember Started")

        lvErrors.Columns.Add(Master.eLang.GetString(99999, "Time"), 80)
        lvErrors.Columns.Add(Master.eLang.GetString(99999, "What happened"), 630)
        Dim entries = ErrorCollector.GetAll
        entries.Reverse()
        lvErrors.Items.AddRange(entries.Select(Function(f) New ListViewItem({f.Time.ToString("T"), f.Message}) With {.Tag = f, .ToolTipText = f.Message}).ToArray)

        Dim btnClose As New Button With {.AutoSize = True, .DialogResult = DialogResult.Cancel, .Text = Master.eLang.GetString(19, "Close")}
        Dim btnClear As New Button With {.AutoSize = True, .Text = Master.eLang.GetString(99999, "Clear List")}
        Dim btnCopy As New Button With {.AutoSize = True, .Text = Master.eLang.GetString(806, "Copy to Clipboard")}
        Dim btnFolder As New Button With {.AutoSize = True, .Text = Master.eLang.GetString(99999, "Open Log Folder")}
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .FlowDirection = FlowDirection.RightToLeft, .Margin = Padding.Empty}
        buttons.Controls.AddRange({btnClose, btnClear, btnCopy, btnFolder})

        Dim layout As New TableLayoutPanel With {.ColumnCount = 1, .Dock = DockStyle.Fill, .Padding = New Padding(9), .RowCount = 4}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 65.0F))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 35.0F))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.Controls.Add(New Label With {
            .AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(3, 0, 3, 9),
            .Text = Master.eLang.GetString(99999, "Ember kept working after these errors, but something may be missing: an image, a website or a Kodi that did not answer. Select a line for the details.")}, 0, 0)
        layout.Controls.Add(lvErrors, 0, 1)
        layout.Controls.Add(txtDetails, 0, 2)
        layout.Controls.Add(buttons, 0, 3)
        Controls.Add(layout)
        CancelButton = btnClose

        AddHandler lvErrors.SelectedIndexChanged,
            Sub() txtDetails.Text = If(lvErrors.SelectedItems.Count = 0, String.Empty, DirectCast(lvErrors.SelectedItems(0).Tag, ErrorCollector.Entry).Details)
        AddHandler btnClear.Click,
            Sub()
                ErrorCollector.Clear()
                Close()
            End Sub
        AddHandler btnCopy.Click,
            Sub()
                Dim text = String.Join(Environment.NewLine, entries.Select(Function(f) String.Concat(f.Time.ToString("s"), " ", f.Details)))
                If text.Length > 0 Then Clipboard.SetText(text)
            End Sub
        AddHandler btnFolder.Click,
            Sub()
                Dim folder = Path.Combine(Functions.AppPath, "Log")
                If Directory.Exists(folder) Then Process.Start(folder)
            End Sub
        ResumeLayout(True)
        If lvErrors.Items.Count > 0 Then lvErrors.Items(0).Selected = True
    End Sub

End Class
