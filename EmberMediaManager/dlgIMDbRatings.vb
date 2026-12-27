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
Imports System.Net.Http
Imports System.Threading
Imports System.Threading.Tasks
Imports EmberAPI
Imports NLog

''' <summary>
''' Fetches the ratings file of IMDb, shows what it would change and stores it if the user agrees
''' </summary>
Public Class dlgIMDbRatings
    Inherits Form

    Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()
    Private Shared ReadOnly client As New HttpClient

    Private ReadOnly lblInfo As New Label With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(3, 0, 3, 9)}
    Private ReadOnly lvSummary As New ListView With {
        .Dock = DockStyle.Fill, .FullRowSelect = True, .HeaderStyle = ColumnHeaderStyle.Nonclickable, .HideSelection = True, .MultiSelect = False, .Scrollable = False, .View = View.Details, .Visible = False}
    Private ReadOnly chkLocked As New CheckBox With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(3, 9, 3, 3), .Visible = False}
    Private ReadOnly pbProgress As New ProgressBar With {.Dock = DockStyle.Fill, .Height = 20, .Margin = New Padding(3, 9, 3, 3), .Style = ProgressBarStyle.Marquee}
    Private ReadOnly btnUpdate As New Button With {.AutoSize = True, .Enabled = False}
    Private ReadOnly btnClose As New Button With {.AutoSize = True}
    Private ReadOnly _cancellation As New CancellationTokenSource
    Private _comparison As IMDbRatingsComparison
    Private _isSaving As Boolean
    Private _saved As List(Of IMDbRatingsComparison.Item)

    ''' <summary>
    ''' True if ratings have been changed and the lists have to be loaded again
    ''' </summary>
    Public Property HasChanged As Boolean
    ''' <summary>
    ''' The changed items, if the user wants their NFO files to be written
    ''' </summary>
    Public Property ItemsForNfo As List(Of IMDbRatingsComparison.Item)
    ''' <summary>
    ''' True if these items have to be sent to Kodi as well
    ''' </summary>
    Public Property WithSync As Boolean

    Public Sub New()
        SuspendLayout()
        AutoScaleDimensions = New SizeF(96.0F, 96.0F)
        AutoScaleMode = AutoScaleMode.Dpi
        Font = New Font("Segoe UI", 8.25F)
        ClientSize = New Size(640, 265)
        FormBorderStyle = FormBorderStyle.FixedDialog
        MaximizeBox = False
        MinimizeBox = False
        ShowIcon = False
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        Text = Master.eLang.GetString(99999, "Update IMDb Ratings")
        lblInfo.MaximumSize = New Size(616, 0)
        lblInfo.Text = Master.eLang.GetString(99999, "Getting the ratings file from IMDb...")
        btnUpdate.Text = Master.eLang.GetString(99999, "Update Ratings")
        btnClose.Text = Master.eLang.GetString(167, "Cancel")

        lvSummary.Columns.Add(String.Empty, 75)
        lvSummary.Columns.Add(Master.eLang.GetString(99999, "New"), 80, HorizontalAlignment.Right)
        lvSummary.Columns.Add(Master.eLang.GetString(99999, "Changed"), 80, HorizontalAlignment.Right)
        lvSummary.Columns.Add(Master.eLang.GetString(99999, "Up to date"), 85, HorizontalAlignment.Right)
        lvSummary.Columns.Add(Master.eLang.GetString(99999, "Locked"), 80, HorizontalAlignment.Right)
        lvSummary.Columns.Add(Master.eLang.GetString(99999, "No IMDb rating"), 110, HorizontalAlignment.Right)
        lvSummary.Columns.Add(Master.eLang.GetString(99999, "No IMDb ID"), 95, HorizontalAlignment.Right)

        Dim lblSource As New Label With {
            .AutoSize = True, .Dock = DockStyle.Fill, .ForeColor = SystemColors.GrayText, .Margin = New Padding(3, 9, 3, 6),
            .Text = "Information courtesy of IMDb (https://www.imdb.com). Used with permission."}
        Dim buttons As New FlowLayoutPanel With {.AutoSize = True, .Dock = DockStyle.Fill, .FlowDirection = FlowDirection.RightToLeft, .Margin = Padding.Empty}
        buttons.Controls.AddRange({btnClose, btnUpdate})

        Dim layout As New TableLayoutPanel With {.ColumnCount = 1, .Dock = DockStyle.Fill, .Padding = New Padding(9), .RowCount = 6}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100.0F))
        For i = 1 To 4
            layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        Next
        layout.Controls.Add(lblInfo, 0, 0)
        layout.Controls.Add(lvSummary, 0, 1)
        layout.Controls.Add(chkLocked, 0, 2)
        layout.Controls.Add(pbProgress, 0, 3)
        layout.Controls.Add(lblSource, 0, 4)
        layout.Controls.Add(buttons, 0, 5)
        Controls.Add(layout)
        CancelButton = btnClose

        AddHandler btnClose.Click, Sub() Close()
        AddHandler btnUpdate.Click, AddressOf Save
        AddHandler chkLocked.CheckedChanged, Sub() ShowSummary()
        AddHandler Shown, AddressOf Compare
        ResumeLayout(True)
    End Sub

    Protected Overrides Sub OnFormClosing(ByVal e As FormClosingEventArgs)
        'the database is being written, which takes a few seconds only
        If _isSaving Then e.Cancel = True Else _cancellation.Cancel()
        MyBase.OnFormClosing(e)
    End Sub

    Private Async Sub Compare(ByVal sender As Object, ByVal e As EventArgs)
        Try
            Dim progress As New Progress(Of Integer)(
                Sub(percent)
                    If IsDisposed OrElse _comparison IsNot Nothing Then Return
                    pbProgress.Style = If(percent < 100, ProgressBarStyle.Continuous, ProgressBarStyle.Marquee)
                    pbProgress.Value = percent
                    If percent = 100 Then lblInfo.Text = Master.eLang.GetString(99999, "Comparing the ratings with your library...")
                End Sub)
            Dim result = Await Task.Run(Async Function()
                                            Dim path = Await IMDbRatings.GetFileAsync(client, Master.TempPath, progress, _cancellation.Token).ConfigureAwait(False)
                                            Return Master.DB.IMDbRatings_Compare(path, _cancellation.Token)
                                        End Function)
            If IsDisposed OrElse _cancellation.IsCancellationRequested Then Return
            _comparison = result
            pbProgress.Visible = False
            Dim locked = _comparison.Changes.Where(Function(f) f.Locked).Count
            chkLocked.Text = String.Format(Master.eLang.GetString(99999, "Also update the {0} locked ones (only their IMDb rating, they stay locked)"), locked.ToString("N0"))
            chkLocked.Visible = locked > 0
            lvSummary.Visible = True
            ShowSummary()
        Catch ex As Exception
            If IsDisposed OrElse _cancellation.IsCancellationRequested Then Return
            logger.Error(ex, "[IMDbRatings] The ratings could not be read")
            pbProgress.Visible = False
            btnClose.Text = Master.eLang.GetString(19, "Close")
            lblInfo.Text = String.Concat(If(TypeOf ex Is HttpRequestException OrElse TypeOf ex Is TimeoutException,
                                            Master.eLang.GetString(99999, "The ratings file could not be downloaded from IMDb. Nothing was changed. Check your internet connection and try again later."),
                                            Master.eLang.GetString(99999, "The ratings file could not be used. Nothing was changed. Try again later.")),
                                         Environment.NewLine, Environment.NewLine, ex.GetBaseException.Message)
        End Try
    End Sub

    Private Sub ShowSummary()
        If _comparison Is Nothing OrElse _saved IsNot Nothing Then Return
        Dim changes = _comparison.GetChanges(chkLocked.Checked)
        lvSummary.Items.Clear()
        For Each summary In _comparison.Summaries
            Dim type = summary.Key
            Dim ofType = changes.Where(Function(f) f.ContentType = type).ToList
            Dim skipped = _comparison.Changes.Where(Function(f) f.ContentType = type).Count - ofType.Count
            Dim name = If(type = Enums.ContentType.Movie, Master.eLang.GetString(36, "Movies"),
                          If(type = Enums.ContentType.TVShow, Master.eLang.GetString(653, "TV Shows"), Master.eLang.GetString(682, "Episodes")))
            lvSummary.Items.Add(New ListViewItem({name}.Concat(
                {ofType.Where(Function(f) f.IsNew).Count, ofType.Where(Function(f) Not f.IsNew).Count, summary.Value.Current, skipped, summary.Value.NoRating, summary.Value.NoID}.
                Select(Function(f) f.ToString("N0"))).ToArray))
        Next
        btnUpdate.Enabled = changes.Count > 0
        If changes.Count > 0 Then
            lblInfo.Text = String.Format(Master.eLang.GetString(99999, "Ember can update {0} IMDb ratings. Nothing has been changed yet. Ratings from other websites are kept, and a backup of the database is made first."), changes.Count.ToString("N0"))
        ElseIf _comparison.Changes.Count > 0 Then
            lblInfo.Text = Master.eLang.GetString(99999, "Everything with a newer IMDb rating is locked. Tick the box below to update it too.")
        Else
            lblInfo.Text = Master.eLang.GetString(99999, "All IMDb ratings are up to date. There is nothing to change.")
            btnClose.Text = Master.eLang.GetString(19, "Close")
        End If
    End Sub

    Private Async Sub Save(ByVal sender As Object, ByVal e As EventArgs)
        If _saved IsNot Nothing Then
            ItemsForNfo = _saved
            WithSync = chkLocked.Checked
            Close()
            Return
        End If
        Dim changes = _comparison.GetChanges(chkLocked.Checked)
        _isSaving = True
        btnUpdate.Enabled = False
        btnClose.Enabled = False
        chkLocked.Enabled = False
        pbProgress.Style = ProgressBarStyle.Marquee
        pbProgress.Visible = True
        lblInfo.Text = Master.eLang.GetString(99999, "Updating the ratings...")
        Try
            Await Task.Run(Sub() Master.DB.IMDbRatings_Apply(changes))
            HasChanged = True
            _saved = changes
            lblInfo.Text = String.Format(Master.eLang.GetString(99999, "{0} IMDb ratings have been updated in Ember's database.{1}{1}The NFO files, which Kodi reads, still have the old ratings. Do you want Ember to write the new ones? This changes the NFO files of these items in your movie and TV show folders, nothing else. You can cancel it at any time.{1}{1}If you close this window instead, the NFO files stay as they are. Reloading movies or TV shows then brings the old ratings back."),
                                         changes.Count.ToString("N0"), Environment.NewLine)
        Catch ex As Exception
            logger.Error(ex, "[IMDbRatings] The ratings could not be saved")
            lblInfo.Text = String.Concat(If(TypeOf ex Is DatabaseBackupException,
                                            Master.eLang.GetString(99999, "Ember could not make a backup of its database first, so nothing was changed. Check that the drive with the Ember folder has free space, then try again."),
                                            Master.eLang.GetString(99999, "The ratings could not be saved. Nothing was changed.")),
                                         Environment.NewLine, Environment.NewLine, ex.Message)
        Finally
            _isSaving = False
            pbProgress.Visible = False
            lvSummary.Visible = False
            chkLocked.Visible = _saved IsNot Nothing AndAlso ModulesManager.Instance.AnySyncEnabled
            chkLocked.Enabled = True
            btnUpdate.Visible = _saved IsNot Nothing
            btnUpdate.Enabled = True
            btnClose.Enabled = True
            If _saved IsNot Nothing Then
                btnUpdate.Text = Master.eLang.GetString(99999, "Write NFO Files")
                chkLocked.Text = Master.eLang.GetString(99999, "Also send them to Kodi (this can take hours if there are many)")
                chkLocked.Checked = False
                btnClose.Focus()
            End If
            btnClose.Text = Master.eLang.GetString(19, "Close")
        End Try
    End Sub

End Class
