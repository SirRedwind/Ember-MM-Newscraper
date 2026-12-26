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
''' Explains what a reload of everything does before it starts
''' </summary>
Public Class dlgReloadAll
    Inherits Form

    Private ReadOnly chkSync As New CheckBox With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(3, 9, 3, 3)}

    ''' <summary>
    ''' True if everything has to be sent to Kodi as well
    ''' </summary>
    Public ReadOnly Property WithSync As Boolean
        Get
            Return chkSync.Checked
        End Get
    End Property

    ''' <param name="content">What is reloaded, for example "4,133 movies"</param>
    ''' <param name="afterSettings">True if a changed setting is the reason</param>
    ''' <param name="canSync">True if a program like Kodi gets the changes of Ember automatically</param>
    Public Sub New(ByVal content As String, ByVal afterSettings As Boolean, ByVal canSync As Boolean)
        SuspendLayout()
        AutoScaleDimensions = New SizeF(96.0F, 96.0F)
        AutoScaleMode = AutoScaleMode.Dpi
        Font = New Font("Segoe UI", 8.25F)
        ClientSize = New Size(500, 100)
        AutoSize = True
        AutoSizeMode = AutoSizeMode.GrowAndShrink
        FormBorderStyle = FormBorderStyle.FixedDialog
        MaximizeBox = False
        MinimizeBox = False
        ShowIcon = False
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        Text = Master.eLang.GetString(99999, "Reload Everything")

        Dim message = String.Format(Master.eLang.GetString(99999, "Ember will read {1} again from the NFO files and folders. This can take several minutes.{0}{0}Changes that are only in Ember's database are replaced with what the NFO files say. For example, IMDb ratings from ""Update IMDb Ratings"" are lost if the NFO files were not rewritten after that."), Environment.NewLine, content)
        If afterSettings Then message = String.Concat(Master.eLang.GetString(99999, "Your new settings are saved. They change how Ember reads what is already in your library, and that needs a reload. You can also do it later with Tools > Reload All."), Environment.NewLine, Environment.NewLine, message)
        Dim lblInfo As New Label With {.AutoSize = True, .Margin = New Padding(3, 0, 3, 6), .MaximumSize = New Size(476, 0), .Text = message}
        chkSync.Text = Master.eLang.GetString(99999, "Also send everything to Kodi (only needed if you changed NFO files yourself)")
        chkSync.Visible = canSync

        Dim btnReload As New Button With {.AutoSize = True, .DialogResult = DialogResult.OK, .Text = Master.eLang.GetString(99999, "Reload")}
        Dim btnCancel As New Button With {.AutoSize = True, .DialogResult = DialogResult.Cancel, .Text = If(afterSettings, Master.eLang.GetString(99999, "Not Now"), Master.eLang.GetString(167, "Cancel"))}
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .FlowDirection = FlowDirection.RightToLeft, .Margin = New Padding(0, 9, 0, 0)}
        buttons.Controls.AddRange({btnCancel, btnReload})
        Dim layout As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 1, .Padding = New Padding(9), .RowCount = 3}
        For i = 1 To 3
            layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Next
        layout.Controls.Add(lblInfo, 0, 0)
        layout.Controls.Add(chkSync, 0, 1)
        layout.Controls.Add(buttons, 0, 2)
        Controls.Add(layout)
        AcceptButton = btnCancel
        CancelButton = btnCancel
        ResumeLayout(True)
    End Sub

End Class
