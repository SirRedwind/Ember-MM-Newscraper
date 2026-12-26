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
Imports System.Threading.Tasks
Imports EmberAPI
Imports NLog

''' <summary>
''' Shows what a list of movie IDs would change and stores it if the user agrees
''' </summary>
Public Class dlgMovieIdList
    Inherits Form

    Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()

    Private ReadOnly lblInfo As New Label With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(3, 0, 3, 9)}
    Private ReadOnly lvMovies As New ListView With {
        .Dock = DockStyle.Fill, .FullRowSelect = True, .HeaderStyle = ColumnHeaderStyle.Nonclickable, .HideSelection = True, .MultiSelect = False, .ShowItemToolTips = True, .View = View.Details}
    Private ReadOnly btnAdd As New Button With {.AutoSize = True}
    Private ReadOnly btnClose As New Button With {.AutoSize = True}
    Private ReadOnly _items As List(Of MovieIdList.Item)
    Private _isSaving As Boolean

    ''' <summary>
    ''' The movies whose details have to be scraped, empty if the user has cancelled
    ''' </summary>
    Public ReadOnly Property MovieIDs As New HashSet(Of Long)

    Public Sub New(ByVal items As List(Of MovieIdList.Item))
        _items = items
        SuspendLayout()
        AutoScaleDimensions = New SizeF(96.0F, 96.0F)
        AutoScaleMode = AutoScaleMode.Dpi
        Font = New Font("Segoe UI", 8.25F)
        ClientSize = New Size(700, 460)
        FormBorderStyle = FormBorderStyle.FixedDialog
        MaximizeBox = False
        MinimizeBox = False
        ShowIcon = False
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        Text = Master.eLang.GetString(99999, "Add Movie IDs from List")
        lblInfo.MaximumSize = New Size(676, 0)
        btnAdd.Text = Master.eLang.GetString(99999, "Add IDs and Get Details")
        btnClose.Text = Master.eLang.GetString(167, "Cancel")

        lvMovies.Columns.Add(Master.eLang.GetString(99999, "Movie File"), 330)
        lvMovies.Columns.Add(Master.eLang.GetString(99999, "TMDB ID"), 75)
        lvMovies.Columns.Add(Master.eLang.GetString(99999, "IMDb ID"), 85)
        lvMovies.Columns.Add(Master.eLang.GetString(99999, "Result"), 160)
        For Each item In _items.OrderByDescending(Function(f) f.State).ThenBy(Function(f) Path.GetFileName(f.Path), StringComparer.CurrentCultureIgnoreCase)
            lvMovies.Items.Add(New ListViewItem({Path.GetFileName(item.Path), If(item.TMDbId = -1, String.Empty, item.TMDbId.ToString), item.IMDbId, GetStateText(item.State)}) With {.ToolTipText = item.Path})
        Next

        Dim count = _items.Where(AddressOf IsUsed).Count
        btnAdd.Enabled = count > 0
        If count > 0 Then
            lblInfo.Text = String.Format(Master.eLang.GetString(99999, "Ember can add the IDs and then get the title, description, cast and other details of {0} movies from the internet. Locked movies are included and stay locked. Images are not changed. A backup of the database is made first."), count.ToString("N0"))
            If count < _items.Count Then lblInfo.Text = String.Concat(lblInfo.Text, " ", String.Format(Master.eLang.GetString(99999, "Skipped: {0}, see the top of the list."), (_items.Count - count).ToString("N0")))
        Else
            lblInfo.Text = Master.eLang.GetString(99999, "Nothing in this list can be used. The movies are not in your library or already have another ID.")
            btnClose.Text = Master.eLang.GetString(19, "Close")
        End If

        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .FlowDirection = FlowDirection.RightToLeft, .Margin = New Padding(0, 6, 0, 0)}
        buttons.Controls.AddRange({btnClose, btnAdd})
        Dim layout As New TableLayoutPanel With {.ColumnCount = 1, .Dock = DockStyle.Fill, .Padding = New Padding(9), .RowCount = 3}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100.0F))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.Controls.Add(lblInfo, 0, 0)
        layout.Controls.Add(lvMovies, 0, 1)
        layout.Controls.Add(buttons, 0, 2)
        Controls.Add(layout)
        CancelButton = btnClose
        AddHandler btnClose.Click, Sub() Close()
        AddHandler btnAdd.Click, AddressOf Save
        ResumeLayout(True)
    End Sub

    Protected Overrides Sub OnFormClosing(ByVal e As FormClosingEventArgs)
        'the database is being written, which takes a second only
        If _isSaving Then e.Cancel = True
        MyBase.OnFormClosing(e)
    End Sub

    ''' <summary>
    ''' A movie that already has the ID of the list is scraped as well, so that an interrupted run can be repeated
    ''' </summary>
    Private Shared Function IsUsed(ByVal item As MovieIdList.Item) As Boolean
        Return item.State = MovieIdList.State.New OrElse item.State = MovieIdList.State.Same
    End Function

    Private Shared Function GetStateText(ByVal state As MovieIdList.State) As String
        Select Case state
            Case MovieIdList.State.New
                Return Master.eLang.GetString(99999, "Gets the ID")
            Case MovieIdList.State.Same
                Return Master.eLang.GetString(99999, "Already has this ID")
            Case MovieIdList.State.Different
                Return Master.eLang.GetString(99999, "Skipped: has another ID")
            Case Else
                Return Master.eLang.GetString(99999, "Skipped: not in Ember")
        End Select
    End Function

    Private Async Sub Save(ByVal sender As Object, ByVal e As EventArgs)
        _isSaving = True
        btnAdd.Enabled = False
        btnClose.Enabled = False
        Try
            If _items.Any(Function(f) f.State = MovieIdList.State.New) Then Await Task.Run(Sub() Master.DB.MovieIdList_Apply(_items))
            MovieIDs.UnionWith(_items.Where(AddressOf IsUsed).Select(Function(f) f.ID))
            _isSaving = False
            Close()
        Catch ex As Exception
            logger.Error(ex, "[MovieIdList] The IDs could not be saved")
            lblInfo.Text = String.Concat(If(TypeOf ex Is DatabaseBackupException,
                                            Master.eLang.GetString(99999, "Ember could not make a backup of its database first, so nothing was changed. Check that the drive with the Ember folder has free space, then try again."),
                                            Master.eLang.GetString(99999, "The IDs could not be saved. Nothing was changed.")),
                                         Environment.NewLine, Environment.NewLine, ex.Message)
            btnClose.Text = Master.eLang.GetString(19, "Close")
        Finally
            _isSaving = False
            btnClose.Enabled = True
        End Try
    End Sub

End Class
