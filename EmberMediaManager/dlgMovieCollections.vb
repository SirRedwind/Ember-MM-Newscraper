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
Imports System.Threading
Imports System.Threading.Tasks
Imports EmberAPI
Imports NLog

''' <summary>
''' Compares the movie sets with the collections of TMDB and lets the user tick what has to be changed
''' </summary>
Public Class dlgMovieCollections
    Inherits Form

    Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()

    Private ReadOnly lblInfo As New Label With {.AutoSize = True, .Dock = DockStyle.Fill, .Margin = New Padding(3, 0, 3, 9)}
    Private ReadOnly lvItems As New BufferedListView With {
        .CheckBoxes = True, .Dock = DockStyle.Fill, .FullRowSelect = True, .HeaderStyle = ColumnHeaderStyle.Nonclickable, .HideSelection = False,
        .MultiSelect = True, .ShowGroups = True, .ShowItemToolTips = True, .View = View.Details, .Visible = False}
    Private ReadOnly pbProgress As New ProgressBar With {.Dock = DockStyle.Fill, .Height = 20, .Margin = New Padding(3, 9, 3, 3)}
    Private ReadOnly lblCount As New Label With {.AutoSize = True, .Anchor = AnchorStyles.Left, .Margin = New Padding(3, 0, 3, 0)}
    Private ReadOnly btnUpdate As New Button With {.AutoSize = True, .Enabled = False}
    Private ReadOnly btnClose As New Button With {.AutoSize = True}
    Private ReadOnly _cancellation As New CancellationTokenSource
    Private _isFilling As Boolean

    ''' <summary>
    ''' The comparison of the library with TMDB
    ''' </summary>
    Public Property Comparison As MovieCollections.Comparison
    ''' <summary>
    ''' What the user wants to change, Nothing if the window was closed
    ''' </summary>
    Public Property ChosenItems As List(Of MovieCollections.Item)

    Public Sub New()
        SuspendLayout()
        AutoScaleDimensions = New SizeF(96.0F, 96.0F)
        AutoScaleMode = AutoScaleMode.Dpi
        Font = New Font("Segoe UI", 8.25F)
        ClientSize = New Size(900, 600)
        MinimumSize = New Size(640, 400)
        MaximizeBox = True
        MinimizeBox = False
        ShowIcon = False
        ShowInTaskbar = False
        StartPosition = FormStartPosition.CenterParent
        Text = Master.eLang.GetString(99999, "Update Movie Collections")
        lblInfo.Text = Master.eLang.GetString(99999, "Asking TMDB which collection each of your movies belongs to. This can take a few minutes...")
        btnUpdate.Text = Master.eLang.GetString(99999, "Update Collections")
        btnClose.Text = Master.eLang.GetString(167, "Cancel")

        lvItems.Columns.Add(Master.eLang.GetString(21, "Title"), 265)
        lvItems.Columns.Add(Master.eLang.GetString(99999, "Collection Now"), 195)
        lvItems.Columns.Add(Master.eLang.GetString(99999, "Collection After"), 240)
        lvItems.Columns.Add(Master.eLang.GetString(99999, "Note"), 140)
        'the same order as in MovieCollections.Kind
        For Each header In {Master.eLang.GetString(99999, "Movies missing from their collection"), Master.eLang.GetString(99999, "Collections with another name on TMDB"),
            Master.eLang.GetString(99999, "Movies that TMDB has in another collection"), Master.eLang.GetString(99999, "Collections of which you have only one movie")}
            lvItems.Groups.Add(New ListViewGroup(header))
        Next

        Dim buttons As New FlowLayoutPanel With {.Anchor = AnchorStyles.Right, .AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .FlowDirection = FlowDirection.RightToLeft, .Margin = Padding.Empty, .WrapContents = False}
        buttons.Controls.AddRange({btnClose, btnUpdate})
        Dim bottom As New TableLayoutPanel With {.AutoSize = True, .AutoSizeMode = AutoSizeMode.GrowAndShrink, .ColumnCount = 2, .Dock = DockStyle.Fill, .Margin = New Padding(0, 6, 0, 0), .RowCount = 1}
        bottom.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))
        bottom.ColumnStyles.Add(New ColumnStyle(SizeType.AutoSize))
        bottom.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        bottom.Controls.Add(lblCount, 0, 0)
        bottom.Controls.Add(buttons, 1, 0)

        Dim layout As New TableLayoutPanel With {.ColumnCount = 1, .Dock = DockStyle.Fill, .Padding = New Padding(9), .RowCount = 4}
        layout.ColumnStyles.Add(New ColumnStyle(SizeType.Percent, 100.0F))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.Percent, 100.0F))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.RowStyles.Add(New RowStyle(SizeType.AutoSize))
        layout.Controls.Add(lblInfo, 0, 0)
        layout.Controls.Add(lvItems, 0, 1)
        layout.Controls.Add(pbProgress, 0, 2)
        layout.Controls.Add(bottom, 0, 3)
        Controls.Add(layout)
        CancelButton = btnClose

        AddHandler btnClose.Click, Sub() Close()
        AddHandler btnUpdate.Click, AddressOf Choose
        AddHandler lvItems.ItemChecked, Sub() ShowCount()
        AddHandler lvItems.KeyDown, AddressOf SelectAll
        AddHandler layout.SizeChanged, Sub() lblInfo.MaximumSize = New Size(Math.Max(100, layout.ClientSize.Width - layout.Padding.Horizontal - lblInfo.Margin.Horizontal), 0)
        AddHandler Shown, AddressOf Compare
        ResumeLayout(True)
    End Sub

    Protected Overrides Sub OnFormClosing(ByVal e As FormClosingEventArgs)
        _cancellation.Cancel()
        MyBase.OnFormClosing(e)
    End Sub

    Private Async Sub Compare(ByVal sender As Object, ByVal e As EventArgs)
        Try
            Dim provider = ModulesManager.Instance.GetMovieCollectionLookup()
            If provider Is Nothing Then Throw New InvalidOperationException(Master.eLang.GetString(99999, "The TMDB module of Ember is not there."))
            Dim progress As New Progress(Of Integer)(Sub(percent) If Not IsDisposed Then pbProgress.Value = Math.Max(pbProgress.Value, Math.Min(100, percent)))
            Dim result = Await Task.Run(Function()
                                            Dim library = Master.DB.MovieCollections_Load()
                                            Return MovieCollections.Compare(library, MovieCollections.LookUp(library, provider, progress, _cancellation.Token))
                                        End Function)
            If IsDisposed OrElse _cancellation.IsCancellationRequested Then Return
            Fill(result)
        Catch ex As Exception
            If IsDisposed OrElse _cancellation.IsCancellationRequested Then Return
            logger.Error(ex, "[MovieCollections] The collections could not be compared")
            pbProgress.Visible = False
            btnClose.Text = Master.eLang.GetString(19, "Close")
            lblInfo.Text = String.Concat(If(TypeOf ex Is IOException,
                                            Master.eLang.GetString(99999, "TMDB could not be reached. Nothing was changed. Check your internet connection and try again later."),
                                            Master.eLang.GetString(99999, "The collections could not be compared. Nothing was changed.")),
                                         Environment.NewLine, Environment.NewLine, ex.GetBaseException.Message)
        End Try
    End Sub

    Private Sub Fill(ByVal result As MovieCollections.Comparison)
        Comparison = result
        pbProgress.Visible = False
        Dim remarks As New List(Of String)
        If result.WithoutID > 0 Then remarks.Add(String.Format(Master.eLang.GetString(99999, "{0} movies have no TMDB or IMDb ID and could not be checked."), result.WithoutID.ToString("N0")))
        If result.Failed > 0 Then remarks.Add(String.Format(Master.eLang.GetString(99999, "TMDB did not answer for {0} movies. Run this again later to check them."), result.Failed.ToString("N0")))
        If result.Items.Count = 0 Then
            lblInfo.Text = String.Join(" ", {Master.eLang.GetString(99999, "Your collections are the same as on TMDB. There is nothing to change.")}.Concat(remarks))
            btnClose.Text = Master.eLang.GetString(19, "Close")
            Return
        End If
        lblInfo.Text = String.Concat(
            Master.eLang.GetString(99999, "Tick what Ember has to change, then choose Update Collections. Nothing has been changed yet."), " ",
            Master.eLang.GetString(99999, "Ember then updates its database, the NFO files of these movies and Kodi. Locked movies are included and stay locked. A backup of the database is made first."),
            Environment.NewLine,
            Master.eLang.GetString(99999, "To tick or untick several lines at once, select them and press the space bar. A click on the name of a group selects the whole group."),
            If(remarks.Count = 0, String.Empty, String.Concat(Environment.NewLine, String.Join(" ", remarks))))

        _isFilling = True
        lvItems.BeginUpdate()
        For Each item In result.Items.OrderBy(Function(f) f.TargetTitle, StringComparer.CurrentCultureIgnoreCase).ThenBy(Function(f) f.Movie?.Year).ThenBy(Function(f) f.Movie?.Title, StringComparer.CurrentCultureIgnoreCase)
            Dim isSet = item.Kind = MovieCollections.Kind.Renamed
            Dim note = If(item.HasTwin, Master.eLang.GetString(99999, "Same ID as another movie"),
                          If(Not isSet AndAlso item.TargetSet Is Nothing, Master.eLang.GetString(99999, "New collection"), String.Empty))
            lvItems.Items.Add(New ListViewItem({
                If(isSet, String.Format(Master.eLang.GetString(99999, "Whole collection (movies: {0})"), item.MovieCount.ToString("N0")), item.Movie.ToString),
                If(item.CurrentSet Is Nothing, String.Empty, item.CurrentSet.Title), item.TargetTitle, note}) With {
                .Checked = item.IsRecommended, .Group = lvItems.Groups(CInt(item.Kind)), .Tag = item})
        Next
        For Each group As ListViewGroup In lvItems.Groups
            group.Header = String.Format("{0} ({1})", group.Header, group.Items.Count.ToString("N0"))
        Next
        lvItems.EndUpdate()
        _isFilling = False
        lvItems.Visible = True
        ShowCount()
    End Sub

    Private Sub ShowCount()
        If _isFilling Then Return
        lblCount.Text = String.Format(Master.eLang.GetString(99999, "{0} of {1} lines are ticked"), lvItems.CheckedItems.Count.ToString("N0"), lvItems.Items.Count.ToString("N0"))
        btnUpdate.Enabled = lvItems.CheckedItems.Count > 0
    End Sub

    Private Sub SelectAll(ByVal sender As Object, ByVal e As KeyEventArgs)
        If e.KeyData <> (Keys.Control Or Keys.A) Then Return
        lvItems.BeginUpdate()
        For Each line As ListViewItem In lvItems.Items
            line.Selected = True
        Next
        lvItems.EndUpdate()
        e.Handled = True
    End Sub

    Private Sub Choose(ByVal sender As Object, ByVal e As EventArgs)
        ChosenItems = lvItems.CheckedItems.Cast(Of ListViewItem).Select(Function(f) DirectCast(f.Tag, MovieCollections.Item)).ToList
        Close()
    End Sub

    ''' <summary>
    ''' Draws many lines without gaps and flicker
    ''' </summary>
    Private NotInheritable Class BufferedListView
        Inherits ListView

        Public Sub New()
            DoubleBuffered = True
        End Sub

    End Class

End Class
