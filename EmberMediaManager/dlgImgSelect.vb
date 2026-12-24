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
Imports NLog
Imports System.Threading
Imports System.Threading.Tasks

Public Class dlgImgSelect

#Region "Fields"

    Shared logger As Logger = LogManager.GetCurrentClassLogger()

    Friend WithEvents bwImgDefaults As New System.ComponentModel.BackgroundWorker
    Friend WithEvents bwImgDownload As New System.ComponentModel.BackgroundWorker

    Private ReadOnly _pickerCancellation As New Threading.CancellationTokenSource
    Private Class ThumbnailRequest
        Public Cancellation As CancellationTokenSource
        Public Completion As Task
    End Class

    Private ReadOnly _thumbnailLoads As New Dictionary(Of MediaContainers.Image, ThumbnailRequest)
    Private ReadOnly _thumbnailAttempts As New HashSet(Of MediaContainers.Image)
    Private ReadOnly _visibleCards As New HashSet(Of Integer)
    Private _categoryCandidates As List(Of iTag)
    Private _categoryDefault As MediaContainers.Image
    Private _categoryStarted As Stopwatch
    Private _firstThumbnailReported As Boolean
    Private _viewportScheduled As Boolean
    Private _previewing As MediaContainers.Image

    Private ReadOnly Property UsesProgressiveThumbnails As Boolean
        Get
            Return tContentType = Enums.ContentType.Movie OrElse tContentType = Enums.ContentType.MovieSet OrElse
                   tContentType = Enums.ContentType.TV OrElse tContentType = Enums.ContentType.TVShow OrElse
                   tContentType = Enums.ContentType.TVSeason OrElse tContentType = Enums.ContentType.TVEpisode
        End Get
    End Property

    Private ReadOnly Property ImageWorkersBusy As Boolean
        Get
            Return bwImgDefaults.IsBusy OrElse bwImgDownload.IsBusy OrElse _thumbnailLoads.Count > 0
        End Get
    End Property
    Private _allowClose As Boolean = False
    Private _closeRequested As Boolean = False
    Private _pendingDialogResult As DialogResult = DialogResult.Cancel

    Public Delegate Sub LoadImage(ByVal sDescription As String, ByVal iIndex As Integer, ByVal isChecked As Boolean, poster As MediaContainers.Image, ByVal text As String)
    Public Delegate Sub Delegate_MeActivate()

    'ListImage
    Private iListImage_DistanceLeft As Integer = 3
    Private iListImage_DistanceTop As Integer = 3
    Private iListImage_NextLeft As Integer = 3
    Private iListImage_NextTop As Integer = 3
    Private iListImage_Location_DiscType As Point = New Point(3, 150)
    Private iListImage_Location_Image As Point = New Point(3, 15)
    Private iListImage_Location_Language As Point = New Point(3, 180)
    Private iListImage_Location_Resolution As Point = New Point(3, 165)
    Private iListImage_Location_Scraper As Point = New Point(3, 0)
    Private iListImage_Size_DiscType As Size = New Size(174, 15)
    Private iListImage_Size_Image As Size = New Size(174, 135)
    Private iListImage_Size_Language As Size = New Size(174, 15)
    Private iListImage_Size_Panel As Size = New Size(180, 200)
    Private iListImage_Size_Resolution As Size = New Size(174, 15)
    Private iListImage_Size_Scraper As Size = New Size(174, 15)
    Private iListImage_Size_Select As Size = New Size(16, 16)
    Private iListImage_Location_Select As Point = New Point(iListImage_Size_Panel.Width - iListImage_Size_Select.Width - 5, 5)

    Private lblListImage_DiscType() As Label
    Private lblListImage_Language() As Label
    Private lblListImageList_Resolution() As Label
    Private lblListImage_Scraper() As Label
    Private pbListImage_Image() As PictureBox
    Private pbListImage_Select() As PictureBox
    Private _invalidListImageEventLogged As Boolean
    Private pnlListImage_Panel() As Panel

    'SubImage
    Private iSubImage_DistanceLeft As Integer = 3
    Private iSubImage_DistanceTop As Integer = 3
    Private iSubImage_NextTop As Integer = 3
    Private iSubImage_Location_Image As Point = New Point(3, 15)
    Private iSubImage_Location_Resolution As Point = New Point(3, 155)
    Private iSubImage_Location_Title As Point = New Point(3, 0)
    Private iSubImage_Size_Image As Size = New Size(174, 135)
    Private iSubImage_Size_Panel As Size = New Size(180, 175)
    Private iSubImage_Size_Resolution As Size = New Size(174, 15)
    Private iSubImage_Size_Title As Size = New Size(174, 15)

    Private lblSubImage_Resolution() As Label
    Private lblSubImage_Title() As Label
    Private pbSubImage_Image() As PictureBox
    Private pnlSubImage_Panel() As Panel

    'SubImage (sizes for banners)
    Private iSubImage_DistanceLeft_Banner As Integer = 3
    Private iSubImage_DistanceTop_Banner As Integer = 3
    Private iSubImage_NextTop_Banner As Integer = 3
    Private iSubImage_Location_Image_Banner As Point = New Point(3, 15)
    Private iSubImage_Location_Resolution_Banner As Point = New Point(3, 155)
    Private iSubImage_Location_Title_Banner As Point = New Point(3, 0)
    Private iSubImage_Size_Image_Banner As Size = New Size(174, 135)
    Private iSubImage_Size_Panel_Banner As Size = New Size(180, 175)
    Private iSubImage_Size_Resolution_Banner As Size = New Size(174, 15)
    Private iSubImage_Size_Title_Banner As Size = New Size(174, 15)

    'TopImage
    Private iTopImage_DistanceLeft As Integer = 3
    Private iTopImage_DistanceTop As Integer = 3
    Private iTopImage_NextLeft As Integer = 3
    Private iTopImage_Location_Image As Point = New Point(3, 15)
    Private iTopImage_Location_Resolution As Point = New Point(3, 155)
    Private iTopImage_Location_Title As Point = New Point(3, 0)
    Private iTopImage_Size_Image As Size = New Size(174, 135)
    Private iTopImage_Size_Panel As Size = New Size(180, 175)
    Private iTopImage_Size_Resolution As Size = New Size(174, 15)
    Private iTopImage_Size_Title As Size = New Size(174, 15)

    Private lblTopImage_Resolution() As Label
    Private lblTopImage_Title() As Label
    Private pbTopImage_Image() As PictureBox
    Private pnlTopImage_Panel() As Panel

    'Parameters
    Private DoAllSeasonsBanner As Boolean = False
    Private DoAllSeasonsFanart As Boolean = False
    Private DoAllSeasonsLandscape As Boolean = False
    Private DoAllSeasonsPoster As Boolean = False
    Private DoEpisodeFanart As Boolean = False
    Private DoEpisodePoster As Boolean = False
    Private DoMainBanner As Boolean = False
    Private DoMainCharacterArt As Boolean = False
    Private DoMainClearArt As Boolean = False
    Private DoMainClearLogo As Boolean = False
    Private DoMainDiscArt As Boolean = False
    Private DoMainExtrafanarts As Boolean = False
    Private DoMainExtrathumbs As Boolean = False
    Private DoMainFanart As Boolean = False
    Private DoMainKeyart As Boolean = False
    Private DoMainLandscape As Boolean = False
    Private DoMainPoster As Boolean = False
    Private DoSeasonBanner As Boolean = False
    Private DoSeasonFanart As Boolean = False
    Private DoSeasonLandscape As Boolean = False
    Private DoSeasonPoster As Boolean = False

    Private DoOnlySeason As Integer = -2

    Private LoadedAllSeasonsBanner As Boolean = False
    Private LoadedAllSeasonsFanart As Boolean = False
    Private LoadedAllSeasonsLandscape As Boolean = False
    Private LoadedAllSeasonsPoster As Boolean = False
    Private LoadedEpisodeFanart As Boolean = False
    Private LoadedEpisodePoster As Boolean = False
    Private LoadedMainBanner As Boolean = False
    Private LoadedMainCharacterArt As Boolean = False
    Private LoadedMainClearArt As Boolean = False
    Private LoadedMainClearLogo As Boolean = False
    Private LoadedMainDiscArt As Boolean = False
    Private LoadedMainExtrafanarts As Boolean = False
    Private LoadedMainExtrathumbs As Boolean = False
    Private LoadedMainFanart As Boolean = False
    Private LoadedMainKeyart As Boolean = False
    Private LoadedMainLandscape As Boolean = False
    Private LoadedMainPoster As Boolean = False
    Private LoadedSeasonBanner As Boolean = False
    Private LoadedSeasonFanart As Boolean = False
    Private LoadedSeasonLandscape As Boolean = False
    Private LoadedSeasonPoster As Boolean = False

    Private currListImage As New iTag
    Private currListImageSelectedSeason As Integer = -2
    Private currListImageSelectedImageType As Enums.ModifierType
    Private currSubImage As New iTag
    Private currSubImageSelectedType As Enums.ModifierType
    Private currTopImage As New iTag

    Private tDBElement As Database.DBElement
    Private tPreferredImagesContainer As New MediaContainers.PreferredImagesContainer
    Private tSearchResultsContainer As New MediaContainers.SearchResultsContainer

    Private tScrapeModifiers As New Structures.ScrapeModifiers
    Private tContentType As Enums.ContentType

#End Region 'Fields

#Region "Properties"

    Public ReadOnly Property Result As New MediaContainers.PreferredImagesContainer

#End Region 'Properties

#Region "Methods"

    Public Sub New()
        ' This call is required by the designer.
        InitializeComponent()
        'Closing is deferred until the image workers have stopped.
        btnCancel.DialogResult = DialogResult.None
        Left = Master.AppPos.Left + (Master.AppPos.Width - Width) \ 2
        Top = Master.AppPos.Top + (Master.AppPos.Height - Height) \ 2
        StartPosition = FormStartPosition.Manual

        'Set panel sizes based on "Fields" settings
        pnlSubImages.Width = iSubImage_DistanceLeft + iSubImage_Size_Panel.Width + 20
        pnlTopImages.Height = iTopImage_DistanceTop + iTopImage_Size_Panel.Height + 20
    End Sub

    Private _preserveMovieArtwork As Boolean

    Public Overloads Function ShowDialog(ByVal DBElement As Database.DBElement, ByVal SearchResultsContainer As MediaContainers.SearchResultsContainer, ByVal ScrapeModifiers As Structures.ScrapeModifiers) As DialogResult
        Return ShowDialog(DBElement, SearchResultsContainer, ScrapeModifiers, False)
    End Function

    Friend Overloads Function ShowDialog(ByVal DBElement As Database.DBElement, ByVal SearchResultsContainer As MediaContainers.SearchResultsContainer, ByVal ScrapeModifiers As Structures.ScrapeModifiers, ByVal PreserveMovieArtwork As Boolean) As DialogResult
        _preserveMovieArtwork = PreserveMovieArtwork
        tSearchResultsContainer = SearchResultsContainer
        tDBElement = DBElement
        tScrapeModifiers = ScrapeModifiers

        Select Case DBElement.ContentType
            Case Enums.ContentType.TVShow
                If ScrapeModifiers.withEpisodes OrElse ScrapeModifiers.withSeasons Then
                    tContentType = Enums.ContentType.TV
                Else
                    tContentType = Enums.ContentType.TVShow
                End If
            Case Enums.ContentType.TVSeason
                tContentType = Enums.ContentType.TVSeason
                DoOnlySeason = DBElement.TVSeason.Season
            Case Else
                tContentType = DBElement.ContentType
                If Master.eSettings.GeneralImageFilter AndAlso Master.eSettings.GeneralImageFilterImagedialog Then
                    'mark all duplicate images in searchcontainer for movie
                    'posters
                    If Master.eSettings.GeneralImageFilterPoster Then
                        Images.FindDuplicateImages(tSearchResultsContainer.MainPosters, DBElement.ContentType, MatchTolerance:=Master.eSettings.GeneralImageFilterPosterMatchTolerance, RemoveDuplicatesFromList:=False)
                        'this will consider IsDuplicate value of all images by moving all duplicate images to bottom
                        Dim orderedList = tSearchResultsContainer.MainPosters.OrderByDescending(Function(x) x.IsDuplicate = False).ToList()
                        tSearchResultsContainer.MainPosters = orderedList
                    End If
                    'fanarts
                    If Master.eSettings.GeneralImageFilterFanart Then
                        Images.FindDuplicateImages(tSearchResultsContainer.MainFanarts, DBElement.ContentType, MatchTolerance:=Master.eSettings.GeneralImageFilterFanartMatchTolerance, RemoveDuplicatesFromList:=False)
                        'this will consider IsDuplicate value of all images by moving all duplicate images to bottom
                        Dim orderedList = tSearchResultsContainer.MainFanarts.OrderByDescending(Function(x) x.IsDuplicate = False).ToList()
                        tSearchResultsContainer.MainFanarts = orderedList
                    End If
                End If
        End Select

        SetParameters()

        Return Master.ShowScrapeDialog(Function() ShowDialog())
    End Function

    Private Sub dlgImgSelect_Load(ByVal sender As Object, ByVal e As EventArgs) Handles Me.Load
        AddHandler MouseWheel, AddressOf MouseWheelEvent
        Functions.PNLDoubleBuffer(pnlImgSelectMain)
        Setup()
    End Sub

    Private Sub dlgImgSelect_Resize(sender As Object, e As EventArgs) Handles MyBase.Resize
        pnlLoading.Location = New Point(CInt((pnlImgSelectMain.Left + (pnlImgSelectMain.Width / 2)) - pnlLoading.Width / 2), CInt((pnlImgSelectMain.Top + (pnlImgSelectMain.Height / 2)) - pnlLoading.Height / 2))
        tmrReorderMainList.Stop()
        tmrReorderMainList.Start()
    End Sub

    Private Sub dlgImgSelect_Shown(ByVal sender As Object, ByVal e As EventArgs) Handles Me.Shown
        If _closeRequested Then Return

        Activate()
        lblStatus.Text = Master.eLang.GetString(953, "(Down)Loading Default Images...")
        pbStatus.Style = ProgressBarStyle.Marquee
        lblStatus.Visible = True
        pbStatus.Visible = True

        bwImgDefaults.WorkerReportsProgress = False
        bwImgDefaults.WorkerSupportsCancellation = True
        If Not bwImgDefaults.IsBusy Then
            bwImgDefaults.RunWorkerAsync()
        End If
    End Sub

    Private Sub dlgImgSelect_FormClosing(ByVal sender As Object, ByVal e As FormClosingEventArgs) Handles Me.FormClosing
        If _allowClose Then Return

        If ImageWorkersBusy Then
            e.Cancel = True
            RequestDialogClose(DialogResult.Cancel)
        End If
    End Sub

    Private Sub AddExtraImage(ByVal tTag As iTag)
        Select Case tTag.ImageType
            Case Enums.ModifierType.MainExtrafanarts
                If Result.ImagesContainer.Extrafanarts.Where(Function(f) f.URLOriginal = tTag.Image.URLOriginal).Count = 0 Then
                    Result.ImagesContainer.Extrafanarts.Add(tTag.Image)
                    AddSubImage(tTag.Image, pnlSubImages.Controls.Count, Enums.ModifierType.MainExtrafanarts, -2)
                    ReorderSubImages()
                End If
            Case Enums.ModifierType.MainExtrathumbs
                If Result.ImagesContainer.Extrathumbs.Where(Function(f) f.URLOriginal = tTag.Image.URLOriginal).Count = 0 Then
                    Result.ImagesContainer.Extrathumbs.Add(tTag.Image)
                    AddSubImage(tTag.Image, pnlSubImages.Controls.Count, Enums.ModifierType.MainExtrathumbs, -2)
                    ReorderSubImages()
                End If
        End Select
    End Sub

    Private Sub AddListImage(ByRef tImage As MediaContainers.Image, ByVal iIndex As Integer, ByVal ModifierType As Enums.ModifierType, Optional ByVal iSeason As Integer = -2)
        Dim tTag As iTag = CreateImageTag(tImage, ModifierType, iSeason, iIndex, loadThumbnail:=False)

        If Not UsesProgressiveThumbnails Then
            ReDim Preserve pnlListImage_Panel(iIndex)
            ReDim Preserve pbListImage_Image(iIndex)
            ReDim Preserve pbListImage_Select(iIndex)
            ReDim Preserve lblListImage_DiscType(iIndex)
            ReDim Preserve lblListImage_Language(iIndex)
            ReDim Preserve lblListImageList_Resolution(iIndex)
            ReDim Preserve lblListImage_Scraper(iIndex)
        End If

        pnlListImage_Panel(iIndex) = New Panel()
        pbListImage_Image(iIndex) = New PictureBox()
        pbListImage_Select(iIndex) = New PictureBox()
        lblListImage_DiscType(iIndex) = New Label()
        lblListImage_Language(iIndex) = New Label()
        lblListImageList_Resolution(iIndex) = New Label()
        lblListImage_Scraper(iIndex) = New Label()

        pbListImage_Select(iIndex).Image = My.Resources.menuAdd
        pbListImage_Select(iIndex).Location = iListImage_Location_Select
        pbListImage_Select(iIndex).Size = iListImage_Size_Select
        pbListImage_Select(iIndex).Tag = tTag
        pbListImage_Select(iIndex).Visible = False

        lblListImage_DiscType(iIndex).AutoSize = False
        lblListImage_DiscType(iIndex).BackColor = Color.White
        lblListImage_DiscType(iIndex).ContextMenuStrip = cmnuListImage
        lblListImage_DiscType(iIndex).Location = iListImage_Location_DiscType
        lblListImage_DiscType(iIndex).Name = iIndex.ToString
        lblListImage_DiscType(iIndex).Size = iListImage_Size_DiscType
        lblListImage_DiscType(iIndex).Tag = tTag
        lblListImage_DiscType(iIndex).Text = tImage.DiscType
        lblListImage_DiscType(iIndex).TextAlign = ContentAlignment.MiddleCenter
        lblListImage_Language(iIndex).AutoSize = False
        lblListImage_Language(iIndex).BackColor = Color.White
        lblListImage_Language(iIndex).ContextMenuStrip = cmnuListImage
        lblListImage_Language(iIndex).Location = iListImage_Location_Language
        lblListImage_Language(iIndex).Name = iIndex.ToString
        lblListImage_Language(iIndex).Size = iListImage_Size_Language
        lblListImage_Language(iIndex).Tag = tTag
        lblListImage_Language(iIndex).Text = tTag.Image.LongLang
        lblListImage_Language(iIndex).TextAlign = ContentAlignment.MiddleCenter
        lblListImageList_Resolution(iIndex).AutoSize = False
        lblListImageList_Resolution(iIndex).BackColor = Color.White
        lblListImageList_Resolution(iIndex).ContextMenuStrip = cmnuListImage
        lblListImageList_Resolution(iIndex).Location = iListImage_Location_Resolution
        lblListImageList_Resolution(iIndex).Name = iIndex.ToString
        lblListImageList_Resolution(iIndex).Size = iListImage_Size_Resolution
        lblListImageList_Resolution(iIndex).Tag = tTag
        lblListImageList_Resolution(iIndex).Text = tTag.strResolution
        lblListImageList_Resolution(iIndex).TextAlign = ContentAlignment.MiddleCenter
        lblListImage_Scraper(iIndex).AutoSize = False
        lblListImage_Scraper(iIndex).BackColor = Color.White
        lblListImage_Scraper(iIndex).ContextMenuStrip = cmnuListImage
        lblListImage_Scraper(iIndex).Location = iListImage_Location_Scraper
        lblListImage_Scraper(iIndex).Name = iIndex.ToString
        lblListImage_Scraper(iIndex).Size = iListImage_Size_Scraper
        lblListImage_Scraper(iIndex).Tag = tTag
        lblListImage_Scraper(iIndex).Text = tTag.Image.Scraper
        lblListImage_Scraper(iIndex).TextAlign = ContentAlignment.MiddleCenter
        pbListImage_Image(iIndex).ContextMenuStrip = cmnuListImage
        SetCardThumbnail(iIndex, tImage)
        pbListImage_Image(iIndex).Location = iListImage_Location_Image
        pbListImage_Image(iIndex).Name = iIndex.ToString
        pbListImage_Image(iIndex).Size = iListImage_Size_Image
        pbListImage_Image(iIndex).SizeMode = PictureBoxSizeMode.Zoom
        pbListImage_Image(iIndex).Tag = tTag
        pnlListImage_Panel(iIndex).BackColor = Color.White
        pnlListImage_Panel(iIndex).BorderStyle = BorderStyle.FixedSingle
        pnlListImage_Panel(iIndex).ContextMenuStrip = cmnuListImage
        pnlListImage_Panel(iIndex).Left = iListImage_NextLeft
        pnlListImage_Panel(iIndex).Name = iIndex.ToString
        pnlListImage_Panel(iIndex).Size = iListImage_Size_Panel
        pnlListImage_Panel(iIndex).Tag = tTag
        pnlListImage_Panel(iIndex).Top = iListImage_NextTop

        pnlListImage_Panel(iIndex).Controls.Add(pbListImage_Select(iIndex))
        pnlListImage_Panel(iIndex).Controls.Add(pbListImage_Image(iIndex))
        pnlListImage_Panel(iIndex).Controls.Add(lblListImage_DiscType(iIndex))
        pnlListImage_Panel(iIndex).Controls.Add(lblListImage_Language(iIndex))
        pnlListImage_Panel(iIndex).Controls.Add(lblListImageList_Resolution(iIndex))
        pnlListImage_Panel(iIndex).Controls.Add(lblListImage_Scraper(iIndex))
        pnlImgSelectMain.Controls.Add(pnlListImage_Panel(iIndex))
        pnlListImage_Panel(iIndex).BringToFront()

        AddHandler pbListImage_Image(iIndex).DoubleClick, AddressOf pbAnyImage_DoubleClick
        AddHandler pbListImage_Image(iIndex).MouseDown, AddressOf pbListImage_MouseDown
        AddHandler pbListImage_Image(iIndex).MouseEnter, AddressOf pbListImage_MouseEnter
        AddHandler pbListImage_Select(iIndex).Click, AddressOf pbSelect_Click
        AddHandler pnlListImage_Panel(iIndex).DoubleClick, AddressOf pnlAnyImage_DoubleClick
        AddHandler pnlListImage_Panel(iIndex).MouseDown, AddressOf pnlListImage_MouseDown
        AddHandler pnlListImage_Panel(iIndex).MouseEnter, AddressOf pnlListImage_MouseEnter
        AddHandler pnlListImage_Panel(iIndex).MouseLeave, AddressOf pnlListImage_MouseLeave
        AddHandler lblListImage_DiscType(iIndex).DoubleClick, AddressOf lblAnyImage_DoubleClick
        AddHandler lblListImage_DiscType(iIndex).MouseDown, AddressOf lblListImage_MouseDown
        AddHandler lblListImage_DiscType(iIndex).MouseEnter, AddressOf lblListImage_MouseEnter
        AddHandler lblListImage_Language(iIndex).DoubleClick, AddressOf lblAnyImage_DoubleClick
        AddHandler lblListImage_Language(iIndex).MouseDown, AddressOf lblListImage_MouseDown
        AddHandler lblListImage_Language(iIndex).MouseEnter, AddressOf lblListImage_MouseEnter
        AddHandler lblListImageList_Resolution(iIndex).DoubleClick, AddressOf lblAnyImage_DoubleClick
        AddHandler lblListImageList_Resolution(iIndex).MouseDown, AddressOf lblListImage_MouseDown
        AddHandler lblListImageList_Resolution(iIndex).MouseEnter, AddressOf lblListImage_MouseEnter
        AddHandler lblListImage_Scraper(iIndex).DoubleClick, AddressOf lblAnyImage_DoubleClick
        AddHandler lblListImage_Scraper(iIndex).MouseDown, AddressOf lblListImage_MouseDown
        AddHandler lblListImage_Scraper(iIndex).MouseEnter, AddressOf lblListImage_MouseEnter

        If UsesProgressiveThumbnails Then Return
        If iListImage_NextLeft + iListImage_Size_Panel.Width + iListImage_DistanceLeft + iListImage_Size_Panel.Width > pnlImgSelectMain.Width - 20 Then
            iListImage_NextLeft = iListImage_DistanceLeft
            iListImage_NextTop = iListImage_NextTop + iListImage_Size_Panel.Height + iListImage_DistanceTop
        Else
            iListImage_NextLeft = iListImage_NextLeft + iListImage_Size_Panel.Width + iListImage_DistanceLeft
        End If
    End Sub

    Private Sub AddSubImage(ByRef tImage As MediaContainers.Image, ByVal iIndex As Integer, ByVal ModifierType As Enums.ModifierType, ByVal iSeason As Integer)
        Dim tTag As iTag = CreateImageTag(tImage, ModifierType, iSeason, iIndex)

        ReDim Preserve pnlSubImage_Panel(iIndex)
        ReDim Preserve pbSubImage_Image(iIndex)
        ReDim Preserve lblSubImage_Resolution(iIndex)
        ReDim Preserve lblSubImage_Title(iIndex)

        pnlSubImage_Panel(iIndex) = New Panel()
        pbSubImage_Image(iIndex) = New PictureBox()
        lblSubImage_Resolution(iIndex) = New Label()
        lblSubImage_Title(iIndex) = New Label()

        lblSubImage_Resolution(iIndex).AutoSize = False
        lblSubImage_Resolution(iIndex).BackColor = Color.White
        lblSubImage_Resolution(iIndex).ContextMenuStrip = cmnuSubImage
        lblSubImage_Resolution(iIndex).Location = iSubImage_Location_Resolution
        lblSubImage_Resolution(iIndex).Name = iIndex.ToString
        lblSubImage_Resolution(iIndex).Size = iSubImage_Size_Resolution
        lblSubImage_Resolution(iIndex).Tag = tTag
        lblSubImage_Resolution(iIndex).Text = tTag.strResolution
        lblSubImage_Resolution(iIndex).TextAlign = ContentAlignment.MiddleCenter
        lblSubImage_Title(iIndex).AutoSize = False
        lblSubImage_Title(iIndex).BackColor = Color.White
        lblSubImage_Title(iIndex).ContextMenuStrip = cmnuSubImage
        lblSubImage_Title(iIndex).Location = iSubImage_Location_Title
        lblSubImage_Title(iIndex).Name = iIndex.ToString
        lblSubImage_Title(iIndex).Size = iSubImage_Size_Title
        lblSubImage_Title(iIndex).Tag = tTag
        lblSubImage_Title(iIndex).Text = tTag.strSeason
        lblSubImage_Title(iIndex).TextAlign = ContentAlignment.MiddleCenter
        pbSubImage_Image(iIndex).ContextMenuStrip = cmnuSubImage
        pbSubImage_Image(iIndex).Image = If(tImage.ImageThumb.Image IsNot Nothing, tImage.ImageThumb.Image,
            If(tImage.ImageOriginal.Image IsNot Nothing, tImage.ImageOriginal.Image, Nothing))
        pbSubImage_Image(iIndex).Location = iSubImage_Location_Image
        pbSubImage_Image(iIndex).Name = iIndex.ToString
        pbSubImage_Image(iIndex).Size = iSubImage_Size_Image
        pbSubImage_Image(iIndex).SizeMode = PictureBoxSizeMode.Zoom
        pbSubImage_Image(iIndex).Tag = tTag
        pnlSubImage_Panel(iIndex).BackColor = Color.White
        pnlSubImage_Panel(iIndex).BorderStyle = BorderStyle.FixedSingle
        pnlSubImage_Panel(iIndex).ContextMenuStrip = cmnuSubImage
        pnlSubImage_Panel(iIndex).Left = iSubImage_DistanceLeft
        pnlSubImage_Panel(iIndex).Name = iIndex.ToString
        pnlSubImage_Panel(iIndex).Size = iSubImage_Size_Panel
        pnlSubImage_Panel(iIndex).Tag = tTag
        pnlSubImage_Panel(iIndex).Top = iSubImage_NextTop

        pnlSubImages.Controls.Add(pnlSubImage_Panel(iIndex))
        pnlSubImage_Panel(iIndex).Controls.Add(pbSubImage_Image(iIndex))
        pnlSubImage_Panel(iIndex).Controls.Add(lblSubImage_Resolution(iIndex))
        pnlSubImage_Panel(iIndex).Controls.Add(lblSubImage_Title(iIndex))
        pnlSubImage_Panel(iIndex).BringToFront()

        AddHandler pbSubImage_Image(iIndex).DoubleClick, AddressOf pbAnyImage_DoubleClick
        AddHandler pbSubImage_Image(iIndex).MouseDown, AddressOf pbSubImage_MouseDown
        AddHandler pnlSubImage_Panel(iIndex).DoubleClick, AddressOf pnlAnyImage_DoubleClick
        AddHandler pnlSubImage_Panel(iIndex).MouseDown, AddressOf pnlSubImage_MouseDown
        AddHandler lblSubImage_Resolution(iIndex).DoubleClick, AddressOf lblAnyImage_DoubleClick
        AddHandler lblSubImage_Resolution(iIndex).MouseDown, AddressOf lblSubImage_MouseDown
        AddHandler lblSubImage_Title(iIndex).DoubleClick, AddressOf lblAnyImage_DoubleClick
        AddHandler lblSubImage_Title(iIndex).MouseDown, AddressOf lblSubImage_MouseDown

        iSubImage_NextTop = iSubImage_NextTop + iSubImage_Size_Panel.Height + iSubImage_DistanceTop
    End Sub

    Private Sub AddTopImage(ByRef tImage As MediaContainers.Image, ByVal iIndex As Integer, ByVal ModifierType As Enums.ModifierType, Optional ByVal iSeason As Integer = -2)
        Dim tTag As iTag = CreateImageTag(tImage, ModifierType, iSeason)

        ReDim Preserve pnlTopImage_Panel(iIndex)
        ReDim Preserve pbTopImage_Image(iIndex)
        ReDim Preserve lblTopImage_Resolution(iIndex)
        ReDim Preserve lblTopImage_Title(iIndex)

        pnlTopImage_Panel(iIndex) = New Panel()
        pbTopImage_Image(iIndex) = New PictureBox()
        lblTopImage_Resolution(iIndex) = New Label()
        lblTopImage_Title(iIndex) = New Label()

        lblTopImage_Resolution(iIndex).AutoSize = False
        lblTopImage_Resolution(iIndex).BackColor = Color.White
        lblTopImage_Resolution(iIndex).ContextMenuStrip = cmnuTopImage
        lblTopImage_Resolution(iIndex).Location = iTopImage_Location_Resolution
        lblTopImage_Resolution(iIndex).Name = iIndex.ToString
        lblTopImage_Resolution(iIndex).Size = iTopImage_Size_Resolution
        lblTopImage_Resolution(iIndex).Tag = tTag
        lblTopImage_Resolution(iIndex).Text = tTag.strResolution
        lblTopImage_Resolution(iIndex).TextAlign = ContentAlignment.MiddleCenter
        lblTopImage_Title(iIndex).AutoSize = False
        lblTopImage_Title(iIndex).BackColor = Color.White
        lblTopImage_Title(iIndex).ContextMenuStrip = cmnuTopImage
        lblTopImage_Title(iIndex).Location = iTopImage_Location_Title
        lblTopImage_Title(iIndex).Name = iIndex.ToString
        lblTopImage_Title(iIndex).Size = iTopImage_Size_Title
        lblTopImage_Title(iIndex).Tag = tTag
        lblTopImage_Title(iIndex).Text = tTag.strTitle
        lblTopImage_Title(iIndex).TextAlign = ContentAlignment.MiddleCenter
        pbTopImage_Image(iIndex).ContextMenuStrip = cmnuTopImage
        pbTopImage_Image(iIndex).Image = If(tImage.ImageThumb.Image IsNot Nothing, tImage.ImageThumb.Image,
            If(tImage.ImageOriginal.Image IsNot Nothing, tImage.ImageOriginal.Image, Nothing))
        pbTopImage_Image(iIndex).Location = iTopImage_Location_Image
        pbTopImage_Image(iIndex).Name = iIndex.ToString
        pbTopImage_Image(iIndex).Size = iTopImage_Size_Image
        pbTopImage_Image(iIndex).SizeMode = PictureBoxSizeMode.Zoom
        pbTopImage_Image(iIndex).Tag = tTag
        pnlTopImage_Panel(iIndex).BackColor = Color.White
        pnlTopImage_Panel(iIndex).BorderStyle = BorderStyle.FixedSingle
        pnlTopImage_Panel(iIndex).ContextMenuStrip = cmnuTopImage
        pnlTopImage_Panel(iIndex).Left = iTopImage_NextLeft
        pnlTopImage_Panel(iIndex).Name = iIndex.ToString
        pnlTopImage_Panel(iIndex).Size = iTopImage_Size_Panel
        pnlTopImage_Panel(iIndex).Tag = tTag
        pnlTopImage_Panel(iIndex).Top = iTopImage_DistanceTop

        pnlTopImages.Controls.Add(pnlTopImage_Panel(iIndex))
        pnlTopImage_Panel(iIndex).Controls.Add(pbTopImage_Image(iIndex))
        pnlTopImage_Panel(iIndex).Controls.Add(lblTopImage_Resolution(iIndex))
        pnlTopImage_Panel(iIndex).Controls.Add(lblTopImage_Title(iIndex))
        pnlTopImage_Panel(iIndex).BringToFront()

        AddHandler pbTopImage_Image(iIndex).DoubleClick, AddressOf pbAnyImage_DoubleClick
        AddHandler pbTopImage_Image(iIndex).MouseDown, AddressOf pbTopImage_MouseDown
        AddHandler pnlTopImage_Panel(iIndex).DoubleClick, AddressOf pnlAnyImage_DoubleClick
        AddHandler pnlTopImage_Panel(iIndex).MouseDown, AddressOf pnlTopImage_MouseDown
        AddHandler lblTopImage_Resolution(iIndex).DoubleClick, AddressOf lblAnyImage_DoubleClick
        AddHandler lblTopImage_Resolution(iIndex).MouseDown, AddressOf lblTopImage_MouseDown
        AddHandler lblTopImage_Title(iIndex).DoubleClick, AddressOf lblAnyImage_DoubleClick
        AddHandler lblTopImage_Title(iIndex).MouseDown, AddressOf lblTopImage_MouseDown

        iTopImage_NextLeft = iTopImage_NextLeft + iTopImage_Size_Panel.Width + iTopImage_DistanceLeft
    End Sub

    Private Sub btnCancel_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnCancel.Click
        RequestDialogClose(DialogResult.Cancel)
    End Sub

    Private Sub CancelImageWorkers()
        _pickerCancellation.Cancel()
        If bwImgDefaults.IsBusy AndAlso bwImgDefaults.WorkerSupportsCancellation Then bwImgDefaults.CancelAsync()
        If bwImgDownload.IsBusy AndAlso bwImgDownload.WorkerSupportsCancellation Then bwImgDownload.CancelAsync()
    End Sub

    Private Sub RequestDialogClose(ByVal result As DialogResult)
        If Not _closeRequested Then
            _closeRequested = True
            _pendingDialogResult = result
        End If

        btnOK.Enabled = False
        btnCancel.Enabled = False
        lblStatus.Text = Master.eLang.GetString(99, "Canceling All Processes...")
        pbStatus.Style = ProgressBarStyle.Marquee
        lblStatus.Visible = True
        pbStatus.Visible = True

        CancelImageWorkers()
        TryCompleteRequestedClose()
    End Sub

    Private Sub TryCompleteRequestedClose()
        If Not _closeRequested OrElse ImageWorkersBusy Then Return

        _allowClose = True
        DialogResult = _pendingDialogResult
    End Sub

    Private Sub ShowImageWorkerError()
        lblStatus.Text = "Unable to load images. See the log for details."
        lblStatus.Visible = True
        pbStatus.Visible = False
        btnOK.Enabled = False
        btnCancel.Enabled = True
    End Sub

    Private Sub btnExtrafanarts_Click(sender As Object, e As EventArgs) Handles btnExtrafanarts.Click
        SubImageTypeChanged(Enums.ModifierType.MainExtrafanarts)
    End Sub

    Private Sub btnExtrathumbs_Click(sender As Object, e As EventArgs) Handles btnExtrathumbs.Click
        SubImageTypeChanged(Enums.ModifierType.MainExtrathumbs)
    End Sub

    Private Sub btnOK_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnOK.Click
        DoneAndClose()
    End Sub

    Private Sub btnSubImageDown_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnSubImageDown.Click
        If Result.ImagesContainer.Extrathumbs.Count > 0 AndAlso currSubImage.iIndex < (Result.ImagesContainer.Extrathumbs.Count - 1) Then
            Dim iIndex As Integer = currSubImage.iIndex
            Dim image = Result.ImagesContainer.Extrathumbs(iIndex)
            Result.ImagesContainer.Extrathumbs.RemoveAt(iIndex)
            Result.ImagesContainer.Extrathumbs.Insert(iIndex + 1, image)
            CreateSubImages()
            DoSelectSubImage(iIndex + 1, CType(pnlSubImage_Panel(iIndex + 1).Tag, iTag))
        End If
    End Sub

    Private Sub btnSubImageUp_Click(ByVal sender As Object, ByVal e As EventArgs) Handles btnSubImageUp.Click
        If Result.ImagesContainer.Extrathumbs.Count > 0 AndAlso currSubImage.iIndex > 0 Then
            Dim iIndex As Integer = currSubImage.iIndex
            Dim image = Result.ImagesContainer.Extrathumbs(iIndex)
            Result.ImagesContainer.Extrathumbs.RemoveAt(iIndex)
            Result.ImagesContainer.Extrathumbs.Insert(iIndex - 1, image)
            CreateSubImages()
            DoSelectSubImage(iIndex - 1, CType(pnlSubImage_Panel(iIndex - 1).Tag, iTag))
        End If
    End Sub

    Private Sub btnSeasonBanner_Click(sender As Object, e As EventArgs) Handles btnSeasonBanner.Click
        SubImageTypeChanged(Enums.ModifierType.SeasonBanner)
    End Sub

    Private Sub btnSeasonFanart_Click(sender As Object, e As EventArgs) Handles btnSeasonFanart.Click
        SubImageTypeChanged(Enums.ModifierType.SeasonFanart)
    End Sub

    Private Sub btnSeasonLandscape_Click(sender As Object, e As EventArgs) Handles btnSeasonLandscape.Click
        SubImageTypeChanged(Enums.ModifierType.SeasonLandscape)
    End Sub

    Private Sub btnSeasonPoster_Click(sender As Object, e As EventArgs) Handles btnSeasonPoster.Click
        SubImageTypeChanged(Enums.ModifierType.SeasonPoster)
    End Sub

    Private Sub bwImgDefaults_DoWork(ByVal sender As Object, ByVal e As System.ComponentModel.DoWorkEventArgs) Handles bwImgDefaults.DoWork
        Try
            Dim elapsed = Stopwatch.StartNew()
            GetPreferredImages()
            logger.Trace("[ImagePicker] Default selection elapsedMs={0}", elapsed.ElapsedMilliseconds)
            If Not UsesProgressiveThumbnails Then DownloadDefaultImages()
            e.Cancel = bwImgDefaults.CancellationPending
        Catch ex As OperationCanceledException When _pickerCancellation.IsCancellationRequested
            e.Cancel = True
        End Try
    End Sub

    Private Sub bwImgDefaults_RunWorkerCompleted(ByVal sender As Object, ByVal e As System.ComponentModel.RunWorkerCompletedEventArgs) Handles bwImgDefaults.RunWorkerCompleted
        If e.Error IsNot Nothing Then
            logger.Error(e.Error, "[dlgImgSelect] [Default Images]")
            If Not _closeRequested Then ShowImageWorkerError()
        ElseIf Not e.Cancelled AndAlso Not _closeRequested Then
            Dim elapsed = Stopwatch.StartNew()
            CreateTopImages()
            logger.Trace("[ImagePicker] Default UI population elapsedMs={0}", elapsed.ElapsedMilliseconds)

            If UsesProgressiveThumbnails Then
                lblStatus.Visible = False
                pbStatus.Visible = False
            Else
                lblStatus.Text = Master.eLang.GetString(954, "(Down)Loading New Images...")
                pbStatus.Style = ProgressBarStyle.Continuous
                bwImgDownload.WorkerReportsProgress = True
                bwImgDownload.WorkerSupportsCancellation = True
                If Not bwImgDownload.IsBusy Then bwImgDownload.RunWorkerAsync()
            End If
        End If

        TryCompleteRequestedClose()
    End Sub

    Private Sub bwImgDownload_DoWork(ByVal sender As Object, ByVal e As System.ComponentModel.DoWorkEventArgs) Handles bwImgDownload.DoWork
        Try
            e.Cancel = DownloadAllImages()
        Catch ex As OperationCanceledException When _pickerCancellation.IsCancellationRequested
            e.Cancel = True
        End Try
    End Sub

    Private Sub bwImgDownload_ProgressChanged(ByVal sender As Object, ByVal e As System.ComponentModel.ProgressChangedEventArgs) Handles bwImgDownload.ProgressChanged
        If _closeRequested Then Return

        If e.UserState.ToString = "progress" Then
            pbStatus.Value = e.ProgressPercentage
        ElseIf e.UserState.ToString = "max" Then
            pbStatus.Value = 0
            pbStatus.Maximum = e.ProgressPercentage
        ElseIf DirectCast(e.UserState, Enums.ModifierType) = currTopImage.ImageType Then
            CreateListImages(currTopImage)
        ElseIf DirectCast(e.UserState, Enums.ModifierType) = currSubImage.ImageType Then
            CreateListImages(currSubImage)
        End If
    End Sub

    Private Sub bwImgDownload_RunWorkerCompleted(ByVal sender As Object, ByVal e As System.ComponentModel.RunWorkerCompletedEventArgs) Handles bwImgDownload.RunWorkerCompleted
        If e.Error IsNot Nothing Then
            logger.Error(e.Error, "[dlgImgSelect] [Candidate Images]")
            If Not _closeRequested Then ShowImageWorkerError()
        ElseIf Not _closeRequested Then
            lblStatus.Visible = False
            pbStatus.Visible = False
        End If

        TryCompleteRequestedClose()
    End Sub

    Private Sub dlgImgSelect_FormClosed(sender As Object, e As FormClosedEventArgs) Handles Me.FormClosed
        _pickerCancellation.Dispose()
    End Sub

    Private Sub ClearListImages()
        iListImage_NextLeft = iListImage_DistanceLeft
        iListImage_NextTop = iListImage_DistanceTop

        If UsesProgressiveThumbnails Then
            For Each index In _visibleCards
                DisposeCard(index)
            Next
            _visibleCards.Clear()
            _categoryCandidates = Nothing
            _categoryDefault = Nothing
            pnlImgSelectMain.AutoScrollMinSize = Size.Empty
            currListImage = New iTag
        ElseIf pnlListImage_Panel IsNot Nothing Then
            For i As Integer = 0 To pnlListImage_Panel.Length - 1
                DisposeCard(i)
            Next
        End If
        pnlListImage_Panel = Nothing
        pbListImage_Image = Nothing
        pbListImage_Select = Nothing
        lblListImage_DiscType = Nothing
        lblListImage_Language = Nothing
        lblListImageList_Resolution = Nothing
        lblListImage_Scraper = Nothing
    End Sub

    Private Sub SetCardThumbnail(index As Integer, art As MediaContainers.Image)
        Dim picture = pbListImage_Image(index)
        Dim previous = picture.Image
        Dim bitmap = If(art.ImageThumb.Image, art.ImageOriginal.Image)
        picture.Image = If(art.IsDuplicate AndAlso bitmap IsNot Nothing,
                           ImageUtils.AddDuplicateStamp(bitmap), bitmap)
        If art.IsDuplicate AndAlso previous IsNot Nothing Then previous.Dispose()
    End Sub

    Private Sub DisposeCard(index As Integer)
        Dim card = pnlListImage_Panel(index)
        If card Is Nothing Then Return
        If DirectCast(card.Tag, iTag).Image.IsDuplicate AndAlso pbListImage_Image(index).Image IsNot Nothing Then
            pbListImage_Image(index).Image.Dispose()
        End If
        card.Dispose()
        pnlListImage_Panel(index) = Nothing
        pbListImage_Image(index) = Nothing
        pbListImage_Select(index) = Nothing
        lblListImage_DiscType(index) = Nothing
        lblListImage_Language(index) = Nothing
        lblListImageList_Resolution(index) = Nothing
        lblListImage_Scraper(index) = Nothing
    End Sub

    Private Sub OpenThumbnailCategory(tag As iTag)
        If _closeRequested OrElse _pickerCancellation.IsCancellationRequested Then Return
        ClearListImages()
        currListImageSelectedSeason = tag.iSeason
        currListImageSelectedImageType = tag.ImageType
        _categoryDefault = tag.Image
        _categoryCandidates = GetListCandidates(tag).ToList()
        _categoryStarted = Stopwatch.StartNew()
        _firstThumbnailReported = False
        pnlLoading.Visible = False
        pnlImgSelectMain.AutoScrollPosition = Point.Empty

        Dim last = _categoryCandidates.Count - 1
        ReDim pnlListImage_Panel(last)
        ReDim pbListImage_Image(last)
        ReDim pbListImage_Select(last)
        ReDim lblListImage_DiscType(last)
        ReDim lblListImage_Language(last)
        ReDim lblListImageList_Resolution(last)
        ReDim lblListImage_Scraper(last)
        UpdateThumbnailViewport()
    End Sub

    Private Sub ThumbnailViewportChanged(sender As Object, e As EventArgs) Handles pnlImgSelectMain.Scroll, pnlImgSelectMain.MouseWheel
        If Not UsesProgressiveThumbnails OrElse _categoryCandidates Is Nothing OrElse _viewportScheduled OrElse
            _closeRequested OrElse Not IsHandleCreated Then Return
        _viewportScheduled = True
        BeginInvoke(New MethodInvoker(
            Sub()
                _viewportScheduled = False
                UpdateThumbnailViewport()
            End Sub))
    End Sub

    Private Sub UpdateThumbnailViewport()
        If _categoryCandidates Is Nothing OrElse _closeRequested OrElse _pickerCancellation.IsCancellationRequested OrElse IsDisposed Then Return

        Dim count = _categoryCandidates.Count
        Dim strideX = iListImage_Size_Panel.Width + iListImage_DistanceLeft
        Dim strideY = iListImage_Size_Panel.Height + iListImage_DistanceTop
        Dim columns = Math.Max(1, (pnlImgSelectMain.ClientSize.Width - 20) \ strideX)
        Dim rows = (count + columns - 1) \ columns
        pnlImgSelectMain.AutoScrollMinSize = New Size(0, rows * strideY + iListImage_DistanceTop)
        Dim offset = pnlImgSelectMain.AutoScrollPosition.Y
        Dim first = Math.Min(count, Math.Max(0, -offset \ strideY) * columns)
        Dim visibleEnd = Math.Min(count, ((-offset + Math.Max(1, pnlImgSelectMain.ClientSize.Height) - 1) \ strideY + 1) * columns)
        Dim prefetchEnd = Math.Min(count, visibleEnd + columns)

        pnlImgSelectMain.SuspendLayout()
        Try
            For Each index In _visibleCards.Where(Function(i) i < first OrElse i >= visibleEnd).ToList()
                DisposeCard(index)
                _visibleCards.Remove(index)
            Next
            For index As Integer = first To visibleEnd - 1
                Dim item = _categoryCandidates(index)
                Dim location As New Point(iListImage_DistanceLeft + (index Mod columns) * strideX,
                                          iListImage_DistanceTop + (index \ columns) * strideY + offset)
                If _visibleCards.Add(index) Then
                    iListImage_NextLeft = location.X
                    iListImage_NextTop = location.Y
                    AddListImage(item.Image, index, item.ImageType, item.iSeason)
                    If currListImage.Image Is item.Image AndAlso currListImage.iIndex = index Then SetCardSelected(index, True)
                Else
                    pnlListImage_Panel(index).Location = location
                End If
            Next
        Finally
            pnlImgSelectMain.ResumeLayout()
        End Try

        ReportFirstThumbnail()
        Dim wanted = _categoryCandidates.Skip(first).Take(prefetchEnd - first).Select(Function(item) item.Image).ToList()
        If _categoryDefault IsNot Nothing Then wanted.Insert(visibleEnd - first, _categoryDefault)
        Dim previews = GetAutomaticPreviews().Where(Function(art) Not wanted.Contains(art)).Distinct().ToList()
        For Each active In _thumbnailLoads
            If Not wanted.Contains(active.Key) AndAlso Not previews.Contains(active.Key) Then active.Value.Cancellation.Cancel()
        Next
        ' Keep one slot free of automatic previews so a newly visible candidate can start promptly.
        Dim automaticPreviewActive = _thumbnailLoads.Keys.Any(Function(art) previews.Contains(art))
        For Each art In wanted.Concat(previews)
            If _thumbnailLoads.Count >= 2 Then Exit For
            Dim automaticPreview = previews.Contains(art)
            If automaticPreview AndAlso automaticPreviewActive Then Exit For
            If Not HasThumbnail(art) AndAlso Not _thumbnailAttempts.Contains(art) AndAlso
                Not _thumbnailLoads.Keys.Any(Function(active) SharesArtworkSource(art, active)) AndAlso
                Not SharesArtworkSource(art, _previewing) Then
                Dim request As New ThumbnailRequest With {
                    .Cancellation = CancellationTokenSource.CreateLinkedTokenSource(_pickerCancellation.Token)
                }
                _thumbnailLoads.Add(art, request)
                request.Completion = LoadThumbnail(art, request.Cancellation)
                automaticPreviewActive = automaticPreviewActive OrElse automaticPreview
            End If
        Next
    End Sub

    Private Iterator Function GetAutomaticPreviews() As IEnumerable(Of MediaContainers.Image)
        If tContentType = Enums.ContentType.Movie OrElse tContentType = Enums.ContentType.MovieSet Then
            ' Movie and movie set top artwork and selected extras also get previews when their cards are present.
            For Each panel As Control In pnlTopImages.Controls.Cast(Of Control)().Concat(pnlSubImages.Controls.Cast(Of Control)())
                If TypeOf panel.Tag Is iTag Then Yield DirectCast(panel.Tag, iTag).Image
            Next
            Return
        End If

        If pnlTopImage_Panel Is Nothing Then Return
        For Each panel In pnlTopImage_Panel
            Dim tag = DirectCast(panel.Tag, iTag)
            Select Case tag.ImageType
                Case Enums.ModifierType.MainPoster, Enums.ModifierType.AllSeasonsPoster,
                     Enums.ModifierType.SeasonPoster, Enums.ModifierType.EpisodePoster,
                     Enums.ModifierType.MainFanart, Enums.ModifierType.AllSeasonsFanart,
                     Enums.ModifierType.SeasonFanart, Enums.ModifierType.EpisodeFanart,
                     Enums.ModifierType.MainBanner, Enums.ModifierType.AllSeasonsBanner, Enums.ModifierType.SeasonBanner
                    Yield tag.Image
            End Select
        Next
    End Function

    Private Shared Function SharesArtworkSource(first As MediaContainers.Image, second As MediaContainers.Image) As Boolean
        If second Is Nothing Then Return False
        If first Is second Then Return True
        Dim paths = {second.CacheThumbPath, second.CacheOriginalPath, second.LocalFilePath}
        Return {first.CacheThumbPath, first.CacheOriginalPath, first.LocalFilePath}.
            Any(Function(path) Not String.IsNullOrEmpty(path) AndAlso paths.Contains(path, StringComparer.OrdinalIgnoreCase))
    End Function

    Private Shared Function HasThumbnail(art As MediaContainers.Image) As Boolean
        Return art.ImageThumb.Image IsNot Nothing OrElse art.ImageOriginal.Image IsNot Nothing
    End Function

    Private Async Function LoadThumbnail(art As MediaContainers.Image, request As CancellationTokenSource) As Task
        Dim input = art.CreatePickerInput()
        Dim timing As New MediaContainers.Image.PickerLoadTiming()
        Dim content = tContentType
        Dim loaded As Boolean
        Try
            loaded = Await Task.Run(Function() input.LoadForPicker(content, False, True, request.Token, timing))
        Catch ex As OperationCanceledException When request.IsCancellationRequested
        Catch ex As Exception
            logger.Warn("[ImagePicker] Candidate thumbnail failed: {0}", ex.GetBaseException().GetType().Name)
        End Try

        Dim cancelled = request.IsCancellationRequested
        art.CompletePickerInput(input, loaded AndAlso Not _closeRequested AndAlso Not _pickerCancellation.IsCancellationRequested)
        _thumbnailLoads.Remove(art)
        request.Dispose()
        If Not cancelled OrElse loaded Then _thumbnailAttempts.Add(art)
        If Not _closeRequested AndAlso Not _pickerCancellation.IsCancellationRequested Then
            If loaded Then RefreshLoadedThumbnail(art)
            UpdateThumbnailViewport()
        End If
        TryCompleteRequestedClose()
    End Function

    Private Sub RefreshLoadedThumbnail(art As MediaContainers.Image)
        If _categoryCandidates IsNot Nothing Then
            For Each index In _visibleCards
                Dim item = _categoryCandidates(index)
                If item.Image IsNot art Then Continue For
                SetCardThumbnail(index, art)
                Dim tag = CreateImageTag(art, item.ImageType, item.iSeason, index, loadThumbnail:=False)
                lblListImageList_Resolution(index).Text = tag.strResolution
                pnlListImage_Panel(index).Tag = tag
                For Each control As Control In pnlListImage_Panel(index).Controls
                    control.Tag = tag
                Next
                If currListImage.Image Is art AndAlso currListImage.iIndex = index Then currListImage = tag
            Next
        End If
        For Each panel In pnlTopImages.Controls.Cast(Of Control)().Concat(pnlSubImages.Controls.Cast(Of Control)())
            If Not TypeOf panel.Tag Is iTag Then Continue For
            Dim tag = DirectCast(panel.Tag, iTag)
            If tag.Image IsNot art Then Continue For
            tag = CreateImageTag(art, tag.ImageType, tag.iSeason, tag.iIndex, loadThumbnail:=False)
            Dim index = Integer.Parse(panel.Name)
            panel.Tag = tag
            If panel.Parent Is pnlTopImages Then
                lblTopImage_Resolution(index).Text = tag.strResolution
                lblTopImage_Resolution(index).Tag = tag
                lblTopImage_Title(index).Tag = tag
                pbTopImage_Image(index).Tag = tag
                pbTopImage_Image(index).Image = If(art.ImageThumb.Image, art.ImageOriginal.Image)
            Else
                lblSubImage_Resolution(index).Text = tag.strResolution
                lblSubImage_Resolution(index).Tag = tag
                lblSubImage_Title(index).Tag = tag
                pbSubImage_Image(index).Tag = tag
                pbSubImage_Image(index).Image = If(art.ImageThumb.Image, art.ImageOriginal.Image)
            End If
        Next
    End Sub

    Private Sub ReportFirstThumbnail()
        If _firstThumbnailReported OrElse Not _visibleCards.Any(Function(index) HasThumbnail(_categoryCandidates(index).Image)) Then Return
        _firstThumbnailReported = True
        logger.Trace("[ImagePicker] First visible candidate thumbnail type={0}; candidates={1}; elapsedMs={2}",
                     currListImageSelectedImageType, _categoryCandidates.Count, _categoryStarted.ElapsedMilliseconds)
    End Sub

    Private Sub ClearSubImages()
        currSubImage = New iTag
        btnSubImageDown.Enabled = False
        btnSubImageUp.Enabled = False
        iSubImage_NextTop = iSubImage_DistanceTop

        If pnlSubImages.Controls.Count > 0 Then
            For iIndex As Integer = 0 To pnlSubImage_Panel.Count - 1
                If pnlSubImage_Panel(iIndex) IsNot Nothing Then
                    If lblSubImage_Resolution(iIndex) IsNot Nothing AndAlso pnlSubImage_Panel(iIndex).Contains(lblSubImage_Resolution(iIndex)) Then
                        lblSubImage_Resolution(iIndex).Dispose()
                        pnlSubImage_Panel(iIndex).Controls.Remove(lblSubImage_Resolution(iIndex))
                    End If
                    If pbSubImage_Image(iIndex) IsNot Nothing AndAlso pnlSubImage_Panel(iIndex).Contains(pbSubImage_Image(iIndex)) Then
                        pbSubImage_Image(iIndex).Dispose()
                        pnlSubImage_Panel(iIndex).Controls.Remove(pbSubImage_Image(iIndex))
                    End If
                    If pnlSubImages.Contains(pnlSubImage_Panel(iIndex)) Then
                        pnlSubImage_Panel(iIndex).Dispose()
                        pnlSubImages.Controls.Remove(pnlSubImage_Panel(iIndex))
                    End If
                End If
            Next
        End If
    End Sub

    Private Sub cmnuListImagePreview_Click(sender As Object, e As EventArgs) Handles cmnuListImagePreview.Click
        Cursor.Current = Cursors.WaitCursor
        currListImage.Image.LoadAndCache(tContentType, True, True)

        If currListImage.Image.ImageOriginal.Image IsNot Nothing Then
            dlgImageViewer.ShowDialog(currListImage.Image.ImageOriginal.Image)
        End If
        Cursor.Current = Cursors.Default
    End Sub

    Private Sub cmnuListImageSelect_Click(sender As Object, e As EventArgs) Handles cmnuListImageSelect.Click
        SetImage(currListImage)
    End Sub

    Private Sub cmnuListImageSelectAll_Click(sender As Object, e As EventArgs) Handles cmnuListImageSelectAll.Click
        If UsesProgressiveThumbnails Then
            If _categoryCandidates Is Nothing Then Return
            ' Cards were inserted at the front, so Select All visited them in reverse order.
            For i As Integer = _categoryCandidates.Count - 1 To 0 Step -1
                Dim item = _categoryCandidates(i)
                SetImage(CreateImageTag(item.Image, item.ImageType, item.iSeason, i, loadThumbnail:=False))
            Next
            If tContentType = Enums.ContentType.Movie Then UpdateThumbnailViewport()
            Return
        End If
        For Each tPanel As Panel In pnlImgSelectMain.Controls
            Dim tImage As iTag = DirectCast(tPanel.Tag, iTag)
            SetImage(tImage)
        Next
    End Sub

    Private Sub cmnuTopImageRestoreOriginal_Click(sender As Object, e As EventArgs) Handles cmnuTopImageRestoreOriginal.Click
        Dim eImageType As Enums.ModifierType = currTopImage.ImageType

        DeselectAllListImages()

        Select Case eImageType
            Case Enums.ModifierType.MainBanner, Enums.ModifierType.AllSeasonsBanner, Enums.ModifierType.SeasonBanner
                Result.ImagesContainer.Banner = tDBElement.ImagesContainer.Banner
                currTopImage = CreateImageTag(Result.ImagesContainer.Banner, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainCharacterArt
                Result.ImagesContainer.CharacterArt = tDBElement.ImagesContainer.CharacterArt
                currTopImage = CreateImageTag(Result.ImagesContainer.CharacterArt, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainClearArt
                Result.ImagesContainer.ClearArt = tDBElement.ImagesContainer.ClearArt
                currTopImage = CreateImageTag(Result.ImagesContainer.ClearArt, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainClearLogo
                Result.ImagesContainer.ClearLogo = tDBElement.ImagesContainer.ClearLogo
                currTopImage = CreateImageTag(Result.ImagesContainer.ClearLogo, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainDiscArt
                Result.ImagesContainer.DiscArt = tDBElement.ImagesContainer.DiscArt
                currTopImage = CreateImageTag(Result.ImagesContainer.DiscArt, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainFanart, Enums.ModifierType.AllSeasonsFanart, Enums.ModifierType.EpisodeFanart, Enums.ModifierType.SeasonFanart
                Result.ImagesContainer.Fanart = tDBElement.ImagesContainer.Fanart
                currTopImage = CreateImageTag(Result.ImagesContainer.Fanart, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainKeyart
                Result.ImagesContainer.Keyart = tDBElement.ImagesContainer.Keyart
                currTopImage = CreateImageTag(Result.ImagesContainer.Keyart, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainLandscape, Enums.ModifierType.AllSeasonsLandscape, Enums.ModifierType.SeasonLandscape
                Result.ImagesContainer.Landscape = tDBElement.ImagesContainer.Landscape
                currTopImage = CreateImageTag(Result.ImagesContainer.Landscape, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainPoster, Enums.ModifierType.AllSeasonsPoster, Enums.ModifierType.EpisodePoster, Enums.ModifierType.SeasonPoster
                Result.ImagesContainer.Poster = tDBElement.ImagesContainer.Poster
                currTopImage = CreateImageTag(Result.ImagesContainer.Poster, eImageType)
                RefreshTopImage(currTopImage)
        End Select
    End Sub

    Private Sub cmnuTopImageRestorePreferred_Click(sender As Object, e As EventArgs) Handles cmnuTopImageRestorePreferred.Click
        Dim eImageType As Enums.ModifierType = currTopImage.ImageType

        DeselectAllListImages()

        Select Case eImageType
            Case Enums.ModifierType.MainBanner, Enums.ModifierType.AllSeasonsBanner, Enums.ModifierType.SeasonBanner
                Result.ImagesContainer.Banner = tPreferredImagesContainer.ImagesContainer.Banner
                currTopImage = CreateImageTag(Result.ImagesContainer.Banner, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainCharacterArt
                Result.ImagesContainer.CharacterArt = tPreferredImagesContainer.ImagesContainer.CharacterArt
                currTopImage = CreateImageTag(Result.ImagesContainer.CharacterArt, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainClearArt
                Result.ImagesContainer.ClearArt = tPreferredImagesContainer.ImagesContainer.ClearArt
                currTopImage = CreateImageTag(Result.ImagesContainer.ClearArt, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainClearLogo
                Result.ImagesContainer.ClearLogo = tPreferredImagesContainer.ImagesContainer.ClearLogo
                currTopImage = CreateImageTag(Result.ImagesContainer.ClearLogo, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainDiscArt
                Result.ImagesContainer.DiscArt = tPreferredImagesContainer.ImagesContainer.DiscArt
                currTopImage = CreateImageTag(Result.ImagesContainer.DiscArt, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainFanart, Enums.ModifierType.AllSeasonsFanart, Enums.ModifierType.EpisodeFanart, Enums.ModifierType.SeasonFanart
                Result.ImagesContainer.Fanart = tPreferredImagesContainer.ImagesContainer.Fanart
                currTopImage = CreateImageTag(Result.ImagesContainer.Fanart, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainKeyart
                Result.ImagesContainer.Keyart = tPreferredImagesContainer.ImagesContainer.Keyart
                currTopImage = CreateImageTag(Result.ImagesContainer.Keyart, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainLandscape, Enums.ModifierType.AllSeasonsLandscape, Enums.ModifierType.SeasonLandscape
                Result.ImagesContainer.Landscape = tPreferredImagesContainer.ImagesContainer.Landscape
                currTopImage = CreateImageTag(Result.ImagesContainer.Landscape, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainPoster, Enums.ModifierType.AllSeasonsPoster, Enums.ModifierType.EpisodePoster, Enums.ModifierType.SeasonPoster
                Result.ImagesContainer.Poster = tPreferredImagesContainer.ImagesContainer.Poster
                currTopImage = CreateImageTag(Result.ImagesContainer.Poster, eImageType)
                RefreshTopImage(currTopImage)
        End Select
    End Sub

    Private Sub cmnuTopImageRemove_Click(sender As Object, e As EventArgs) Handles cmnuTopImageRemove.Click
        Dim eImageType As Enums.ModifierType = currTopImage.ImageType

        DeselectAllListImages()

        Select Case eImageType
            Case Enums.ModifierType.MainBanner, Enums.ModifierType.AllSeasonsBanner, Enums.ModifierType.SeasonBanner
                Result.ImagesContainer.Banner = New MediaContainers.Image
                currTopImage = CreateImageTag(New MediaContainers.Image, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainCharacterArt
                Result.ImagesContainer.CharacterArt = New MediaContainers.Image
                currTopImage = CreateImageTag(New MediaContainers.Image, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainClearArt
                Result.ImagesContainer.ClearArt = New MediaContainers.Image
                currTopImage = CreateImageTag(New MediaContainers.Image, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainClearLogo
                Result.ImagesContainer.ClearLogo = New MediaContainers.Image
                currTopImage = CreateImageTag(New MediaContainers.Image, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainDiscArt
                Result.ImagesContainer.DiscArt = New MediaContainers.Image
                currTopImage = CreateImageTag(New MediaContainers.Image, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainFanart, Enums.ModifierType.AllSeasonsFanart, Enums.ModifierType.EpisodeFanart, Enums.ModifierType.SeasonFanart
                Result.ImagesContainer.Fanart = New MediaContainers.Image
                currTopImage = CreateImageTag(New MediaContainers.Image, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainKeyart
                Result.ImagesContainer.Keyart = New MediaContainers.Image
                currTopImage = CreateImageTag(New MediaContainers.Image, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainLandscape, Enums.ModifierType.AllSeasonsLandscape, Enums.ModifierType.SeasonLandscape
                Result.ImagesContainer.Landscape = New MediaContainers.Image
                currTopImage = CreateImageTag(New MediaContainers.Image, eImageType)
                RefreshTopImage(currTopImage)
            Case Enums.ModifierType.MainPoster, Enums.ModifierType.AllSeasonsPoster, Enums.ModifierType.EpisodePoster, Enums.ModifierType.SeasonPoster
                Result.ImagesContainer.Poster = New MediaContainers.Image
                currTopImage = CreateImageTag(New MediaContainers.Image, eImageType)
                RefreshTopImage(currTopImage)
        End Select
    End Sub

    Private Sub cmnuSubImageRemove_Click(sender As Object, e As EventArgs) Handles cmnuSubImageRemove.Click
        Dim iSeason As Integer = currSubImage.iSeason
        Dim eImageType As Enums.ModifierType = currSubImage.ImageType

        DeselectAllListImages()

        Select Case eImageType
            Case Enums.ModifierType.AllSeasonsBanner, Enums.ModifierType.SeasonBanner
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Banner = New MediaContainers.Image
                currSubImage = CreateImageTag(New MediaContainers.Image, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.AllSeasonsFanart, Enums.ModifierType.SeasonFanart
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Fanart = New MediaContainers.Image
                currSubImage = CreateImageTag(New MediaContainers.Image, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.AllSeasonsLandscape, Enums.ModifierType.SeasonLandscape
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Landscape = New MediaContainers.Image
                currSubImage = CreateImageTag(New MediaContainers.Image, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.AllSeasonsPoster, Enums.ModifierType.SeasonPoster
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Poster = New MediaContainers.Image
                currSubImage = CreateImageTag(New MediaContainers.Image, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.MainExtrafanarts
                Result.ImagesContainer.Extrafanarts.Remove(currSubImage.Image)
                CreateSubImages()
            Case Enums.ModifierType.MainExtrathumbs
                Result.ImagesContainer.Extrathumbs.Remove(currSubImage.Image)
                CreateSubImages()
        End Select
    End Sub

    Private Sub cmnuSubImageRemoveAll_Click(sender As Object, e As EventArgs) Handles cmnuSubImageRemoveAll.Click
        Dim iSeason As Integer = currSubImage.iSeason
        Dim eImageType As Enums.ModifierType = currSubImage.ImageType

        DeselectAllListImages()

        Select Case eImageType
            Case Enums.ModifierType.MainExtrafanarts
                Result.ImagesContainer.Extrafanarts.Clear()
                CreateSubImages()
            Case Enums.ModifierType.MainExtrathumbs
                Result.ImagesContainer.Extrathumbs.Clear()
                CreateSubImages()
        End Select
    End Sub

    Private Sub cmnuSubImageRestoreOriginal_Click(sender As Object, e As EventArgs) Handles cmnuSubImageRestoreOriginal.Click
        Dim iSeason As Integer = currSubImage.iSeason
        Dim eImageType As Enums.ModifierType = currSubImage.ImageType

        DeselectAllListImages()

        Select Case eImageType
            Case Enums.ModifierType.AllSeasonsBanner, Enums.ModifierType.SeasonBanner
                Dim sImg As MediaContainers.Image = tDBElement.Seasons.FirstOrDefault(Function(s) s.TVSeason.Season = iSeason).ImagesContainer.Banner
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Banner = sImg
                currSubImage = CreateImageTag(sImg, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.AllSeasonsFanart, Enums.ModifierType.SeasonFanart
                Dim sImg As MediaContainers.Image = tDBElement.Seasons.FirstOrDefault(Function(s) s.TVSeason.Season = iSeason).ImagesContainer.Fanart
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Fanart = sImg
                currSubImage = CreateImageTag(sImg, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.AllSeasonsLandscape, Enums.ModifierType.SeasonLandscape
                Dim sImg As MediaContainers.Image = tDBElement.Seasons.FirstOrDefault(Function(s) s.TVSeason.Season = iSeason).ImagesContainer.Landscape
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Landscape = sImg
                currSubImage = CreateImageTag(sImg, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.AllSeasonsPoster, Enums.ModifierType.SeasonPoster
                Dim sImg As MediaContainers.Image = tDBElement.Seasons.FirstOrDefault(Function(s) s.TVSeason.Season = iSeason).ImagesContainer.Poster
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Poster = sImg
                currSubImage = CreateImageTag(sImg, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.MainExtrafanarts
                If MessageBox.Show(Master.eLang.GetString(99999, "Are you sure you want to reset to the default list of Extrafanarts?"), Master.eLang.GetString(99999, "Reload default list"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) = DialogResult.OK Then
                    Result.ImagesContainer.Extrafanarts.Clear()
                    Result.ImagesContainer.Extrafanarts.AddRange(tDBElement.ImagesContainer.Extrafanarts)
                    CreateSubImages()
                End If
            Case Enums.ModifierType.MainExtrathumbs
                If MessageBox.Show(Master.eLang.GetString(99999, "Are you sure you want to reset to the default list of Extrathumbs?"), Master.eLang.GetString(99999, "Reload default list"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) = DialogResult.OK Then
                    Result.ImagesContainer.Extrathumbs.Clear()
                    Result.ImagesContainer.Extrathumbs.AddRange(tDBElement.ImagesContainer.Extrathumbs.OrderBy(Function(f) f.Index))
                    CreateSubImages()
                End If
        End Select
    End Sub

    Private Sub cmnuSubImageRestorePreferred_Click(sender As Object, e As EventArgs) Handles cmnuSubImageRestorePreferred.Click
        Dim iSeason As Integer = currSubImage.iSeason
        Dim eImageType As Enums.ModifierType = currSubImage.ImageType

        DeselectAllListImages()

        Select Case eImageType
            Case Enums.ModifierType.AllSeasonsBanner, Enums.ModifierType.SeasonBanner
                Dim sImg As MediaContainers.Image = tPreferredImagesContainer.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Banner
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Banner = sImg
                currSubImage = CreateImageTag(sImg, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.AllSeasonsFanart, Enums.ModifierType.SeasonFanart
                Dim sImg As MediaContainers.Image = tPreferredImagesContainer.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Fanart
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Fanart = sImg
                currSubImage = CreateImageTag(sImg, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.AllSeasonsLandscape, Enums.ModifierType.SeasonLandscape
                Dim sImg As MediaContainers.Image = tPreferredImagesContainer.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Landscape
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Landscape = sImg
                currSubImage = CreateImageTag(sImg, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.AllSeasonsPoster, Enums.ModifierType.SeasonPoster
                Dim sImg As MediaContainers.Image = tPreferredImagesContainer.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Poster
                Result.Seasons.FirstOrDefault(Function(s) s.Season = iSeason).Poster = sImg
                currSubImage = CreateImageTag(sImg, eImageType, iSeason)
                RefreshSubImage(currSubImage)
            Case Enums.ModifierType.MainExtrafanarts
                If MessageBox.Show(Master.eLang.GetString(99999, "Are you sure you want to reset to the default list of Extrafanarts?"), Master.eLang.GetString(99999, "Reload default list"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) = DialogResult.OK Then
                    Result.ImagesContainer.Extrafanarts.Clear()
                    Result.ImagesContainer.Extrafanarts.AddRange(tPreferredImagesContainer.ImagesContainer.Extrafanarts)
                    CreateSubImages()
                End If
            Case Enums.ModifierType.MainExtrathumbs
                If MessageBox.Show(Master.eLang.GetString(99999, "Are you sure you want to reset to the default list of Extrathumbs?"), Master.eLang.GetString(99999, "Reload default list"), MessageBoxButtons.OKCancel, MessageBoxIcon.Warning) = DialogResult.OK Then
                    Result.ImagesContainer.Extrathumbs.Clear()
                    Result.ImagesContainer.Extrathumbs.AddRange(tPreferredImagesContainer.ImagesContainer.Extrathumbs.OrderBy(Function(f) f.Index))
                    CreateSubImages()
                End If
        End Select
    End Sub

    Private Function CreateImageTag(ByRef tImage As MediaContainers.Image, ByVal ModifierType As Enums.ModifierType, Optional ByVal iSeason As Integer = -2, Optional ByVal iIndex As Integer = -1, Optional loadThumbnail As Boolean = True) As iTag
        Dim nTag As New iTag

        nTag.Image = tImage
        nTag.ImageType = ModifierType

        If loadThumbnail AndAlso Not UsesProgressiveThumbnails Then tImage.LoadAndCache(tContentType, False, True)

        'Description
        If tImage IsNot Nothing AndAlso tImage.ImageOriginal IsNot Nothing AndAlso tImage.ImageOriginal.Image IsNot Nothing Then
            Dim imgText As String = String.Empty
            If String.IsNullOrEmpty(tImage.Width) OrElse String.IsNullOrEmpty(tImage.Height) Then
                nTag.strResolution = String.Format("{0}x{1}", tImage.ImageOriginal.Image.Size.Width, tImage.ImageOriginal.Image.Size.Height)
            Else
                nTag.strResolution = String.Format("{0}x{1}", tImage.Width, tImage.Height)
            End If
        ElseIf tImage IsNot Nothing AndAlso tImage.ImageThumb IsNot Nothing AndAlso tImage.ImageThumb.Image IsNot Nothing Then
            Dim width As Double
            Dim height As Double
            If Not Double.TryParse(tImage.Width, width) OrElse Not Double.TryParse(tImage.Height, height) OrElse
                width = 0 OrElse height = 0 Then
                nTag.strResolution = String.Concat("unknown", Environment.NewLine, tImage.LongLang)
            Else
                nTag.strResolution = String.Format("{0}x{1}", tImage.Width, tImage.Height)
            End If
        End If

        'Index
        If Not iIndex = -1 Then
            nTag.iIndex = iIndex
        End If

        'Season
        If iSeason = -1 Then
            nTag.iSeason = -1
            nTag.strSeason = Master.eLang.GetString(1256, "* All Seasons")
        ElseIf iSeason = 0 Then
            nTag.iSeason = 0
            nTag.strSeason = Master.eLang.GetString(655, "Season Specials")
        ElseIf Not iSeason = -2 Then
            nTag.iSeason = iSeason
            nTag.strSeason = String.Format(Master.eLang.GetString(726, "Season {0}"), iSeason)
        Else
            nTag.iSeason = tImage.Season
            nTag.strSeason = String.Empty
        End If

        'Title
        Select Case ModifierType
            Case Enums.ModifierType.MainBanner, Enums.ModifierType.AllSeasonsBanner, Enums.ModifierType.SeasonBanner
                nTag.strTitle = Master.eLang.GetString(838, "Banner")
            Case Enums.ModifierType.MainCharacterArt
                nTag.strTitle = Master.eLang.GetString(1140, "CharacterArt")
            Case Enums.ModifierType.MainClearArt
                nTag.strTitle = Master.eLang.GetString(1096, "ClearArt")
            Case Enums.ModifierType.MainClearLogo
                nTag.strTitle = Master.eLang.GetString(1097, "ClearLogo")
            Case Enums.ModifierType.MainDiscArt
                nTag.strTitle = Master.eLang.GetString(1098, "DiscArt")
            Case Enums.ModifierType.MainFanart, Enums.ModifierType.AllSeasonsFanart, Enums.ModifierType.EpisodeFanart, Enums.ModifierType.SeasonFanart
                nTag.strTitle = Master.eLang.GetString(149, "Fanart")
            Case Enums.ModifierType.MainKeyart
                nTag.strTitle = Master.eLang.GetString(1237, "Keyart")
            Case Enums.ModifierType.MainLandscape, Enums.ModifierType.AllSeasonsLandscape, Enums.ModifierType.SeasonLandscape
                nTag.strTitle = Master.eLang.GetString(1035, "Landscape")
            Case Enums.ModifierType.MainPoster, Enums.ModifierType.AllSeasonsPoster, Enums.ModifierType.EpisodePoster, Enums.ModifierType.SeasonPoster
                nTag.strTitle = Master.eLang.GetString(148, "Poster")
        End Select

        Return nTag
    End Function

    Private Sub CreateListImages(ByVal tTag As iTag)
        If UsesProgressiveThumbnails Then
            OpenThumbnailCategory(tTag)
            Return
        End If
        Dim elapsed = Stopwatch.StartNew()
        pnlImgSelectMain.SuspendLayout()
        Try
            ClearListImages()

            currListImageSelectedSeason = tTag.iSeason
            currListImageSelectedImageType = tTag.ImageType

            pnlLoading.Visible = True

            Select Case tTag.ImageType
                Case Enums.ModifierType.AllSeasonsBanner
                    If LoadedMainBanner AndAlso LoadedSeasonBanner Then FillListImages(tTag)
                Case Enums.ModifierType.AllSeasonsFanart
                    If LoadedMainFanart AndAlso LoadedSeasonFanart Then FillListImages(tTag)
                Case Enums.ModifierType.AllSeasonsLandscape
                    If LoadedMainLandscape AndAlso LoadedSeasonLandscape Then FillListImages(tTag)
                Case Enums.ModifierType.AllSeasonsPoster
                    If LoadedMainPoster AndAlso LoadedSeasonPoster Then FillListImages(tTag)
                Case Enums.ModifierType.EpisodeFanart
                    If LoadedMainFanart AndAlso LoadedEpisodeFanart Then FillListImages(tTag)
                Case Enums.ModifierType.EpisodePoster
                    If LoadedEpisodePoster Then FillListImages(tTag)
                Case Enums.ModifierType.MainBanner
                    If LoadedMainBanner Then FillListImages(tTag)
                Case Enums.ModifierType.MainCharacterArt
                    If LoadedMainCharacterArt Then FillListImages(tTag)
                Case Enums.ModifierType.MainClearArt
                    If LoadedMainClearArt Then FillListImages(tTag)
                Case Enums.ModifierType.MainClearLogo
                    If LoadedMainClearLogo Then FillListImages(tTag)
                Case Enums.ModifierType.MainDiscArt
                    If LoadedMainDiscArt Then FillListImages(tTag)
                Case Enums.ModifierType.MainExtrafanarts
                    If LoadedMainFanart Then FillListImages(tTag)
                Case Enums.ModifierType.MainExtrathumbs
                    If LoadedMainFanart Then FillListImages(tTag)
                Case Enums.ModifierType.MainFanart
                    If LoadedMainFanart Then FillListImages(tTag)
                Case Enums.ModifierType.MainKeyart
                    If LoadedMainKeyart Then FillListImages(tTag)
                Case Enums.ModifierType.MainLandscape
                    If LoadedMainLandscape Then FillListImages(tTag)
                Case Enums.ModifierType.MainPoster
                    If LoadedMainPoster Then FillListImages(tTag)
                Case Enums.ModifierType.SeasonBanner
                    If LoadedSeasonBanner Then FillListImages(tTag)
                Case Enums.ModifierType.SeasonFanart
                    If LoadedMainFanart AndAlso LoadedSeasonFanart Then FillListImages(tTag)
                Case Enums.ModifierType.SeasonLandscape
                    If LoadedSeasonLandscape Then FillListImages(tTag)
                Case Enums.ModifierType.SeasonPoster
                    If LoadedSeasonPoster Then FillListImages(tTag)
            End Select
        Finally
            pnlImgSelectMain.ResumeLayout()
            logger.Trace("[ImagePicker] Candidate UI population content={0}; type={1}; items={2}; elapsedMs={3}",
                         tContentType, tTag.ImageType, pnlImgSelectMain.Controls.Count, elapsed.ElapsedMilliseconds)
        End Try
    End Sub

    Private Sub CreateSubImages()
        Dim iCount As Integer = 0

        ClearSubImages()

        If currSubImageSelectedType = Enums.ModifierType.MainExtrafanarts AndAlso DoMainExtrafanarts Then
            For Each img In Result.ImagesContainer.Extrafanarts
                AddSubImage(img, iCount, Enums.ModifierType.MainExtrafanarts, -2)
                iCount += 1
            Next
        ElseIf currSubImageSelectedType = Enums.ModifierType.MainExtrathumbs AndAlso DoMainExtrathumbs Then
            For Each img In Result.ImagesContainer.Extrathumbs
                AddSubImage(img, iCount, Enums.ModifierType.MainExtrathumbs, -2)
                iCount += 1
            Next
        ElseIf currSubImageSelectedType = Enums.ModifierType.SeasonBanner AndAlso DoSeasonBanner Then
            For Each sSeason As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.Where(Function(f) f.Season = -1)
                AddSubImage(sSeason.Banner, iCount, Enums.ModifierType.AllSeasonsBanner, sSeason.Season)
                iCount += 1
            Next
            For Each sSeason As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.Where(Function(f) Not f.Season = -1).OrderBy(Function(f) f.Season)
                AddSubImage(sSeason.Banner, iCount, Enums.ModifierType.SeasonBanner, sSeason.Season)
                iCount += 1
            Next
        ElseIf currSubImageSelectedType = Enums.ModifierType.SeasonFanart AndAlso DoSeasonFanart Then
            For Each sSeason As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.Where(Function(f) f.Season = -1)
                AddSubImage(sSeason.Fanart, iCount, Enums.ModifierType.AllSeasonsFanart, sSeason.Season)
                iCount += 1
            Next
            For Each sSeason As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.Where(Function(f) Not f.Season = -1).OrderBy(Function(f) f.Season)
                AddSubImage(sSeason.Fanart, iCount, Enums.ModifierType.SeasonFanart, sSeason.Season)
                iCount += 1
            Next
        ElseIf currSubImageSelectedType = Enums.ModifierType.SeasonLandscape AndAlso DoSeasonLandscape Then
            For Each sSeason As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.Where(Function(f) f.Season = -1)
                AddSubImage(sSeason.Landscape, iCount, Enums.ModifierType.AllSeasonsLandscape, sSeason.Season)
                iCount += 1
            Next
            For Each sSeason As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.Where(Function(f) Not f.Season = -1).OrderBy(Function(f) f.Season)
                AddSubImage(sSeason.Landscape, iCount, Enums.ModifierType.SeasonLandscape, sSeason.Season)
                iCount += 1
            Next
        ElseIf currSubImageSelectedType = Enums.ModifierType.SeasonPoster AndAlso DoSeasonPoster Then
            For Each sSeason As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.Where(Function(f) f.Season = -1)
                AddSubImage(sSeason.Poster, iCount, Enums.ModifierType.AllSeasonsPoster, sSeason.Season)
                iCount += 1
            Next
            For Each sSeason As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.Where(Function(f) Not f.Season = -1).OrderBy(Function(f) f.Season)
                AddSubImage(sSeason.Poster, iCount, Enums.ModifierType.SeasonPoster, sSeason.Season)
                iCount += 1
            Next
        End If
    End Sub

    Private Sub CreateTopImages()
        Dim noTopImages As Boolean = True
        Dim iCount As Integer = 0

        'While Movie / MovieSet / TV / TVShow scraping
        If DoMainPoster Then
            AddTopImage(Result.ImagesContainer.Poster, iCount, Enums.ModifierType.MainPoster)
            iCount += 1
            noTopImages = False
        End If
        If DoMainKeyart Then
            AddTopImage(Result.ImagesContainer.Keyart, iCount, Enums.ModifierType.MainKeyart)
            iCount += 1
            noTopImages = False
        End If
        If DoMainFanart Then
            AddTopImage(Result.ImagesContainer.Fanart, iCount, Enums.ModifierType.MainFanart)
            iCount += 1
            noTopImages = False
        End If
        If DoMainBanner Then
            AddTopImage(Result.ImagesContainer.Banner, iCount, Enums.ModifierType.MainBanner)
            iCount += 1
            noTopImages = False
        End If
        If DoMainCharacterArt Then
            AddTopImage(Result.ImagesContainer.CharacterArt, iCount, Enums.ModifierType.MainCharacterArt)
            iCount += 1
            noTopImages = False
        End If
        If DoMainClearArt Then
            AddTopImage(Result.ImagesContainer.ClearArt, iCount, Enums.ModifierType.MainClearArt)
            iCount += 1
            noTopImages = False
        End If
        If DoMainClearLogo Then
            AddTopImage(Result.ImagesContainer.ClearLogo, iCount, Enums.ModifierType.MainClearLogo)
            iCount += 1
            noTopImages = False
        End If
        If DoMainDiscArt Then
            AddTopImage(Result.ImagesContainer.DiscArt, iCount, Enums.ModifierType.MainDiscArt)
            iCount += 1
            noTopImages = False
        End If
        If DoMainLandscape Then
            AddTopImage(Result.ImagesContainer.Landscape, iCount, Enums.ModifierType.MainLandscape)
            iCount += 1
            noTopImages = False
        End If

        'While TVEpisode scraping
        If DoEpisodePoster AndAlso tContentType = Enums.ContentType.TVEpisode Then
            AddTopImage(Result.ImagesContainer.Poster, iCount, Enums.ModifierType.EpisodePoster)
            iCount += 1
            noTopImages = False
        End If
        If DoEpisodeFanart AndAlso tContentType = Enums.ContentType.TVEpisode Then
            AddTopImage(Result.ImagesContainer.Fanart, iCount, Enums.ModifierType.EpisodeFanart)
            iCount += 1
            noTopImages = False
        End If

        'While TVSeason scraping
        If DoAllSeasonsPoster AndAlso tContentType = Enums.ContentType.TVSeason Then
            AddTopImage(Result.ImagesContainer.Poster, iCount, Enums.ModifierType.AllSeasonsPoster, DoOnlySeason)
            iCount += 1
            noTopImages = False
        End If
        If DoAllSeasonsFanart AndAlso tContentType = Enums.ContentType.TVSeason Then
            AddTopImage(Result.ImagesContainer.Fanart, iCount, Enums.ModifierType.AllSeasonsFanart, DoOnlySeason)
            iCount += 1
            noTopImages = False
        End If
        If DoAllSeasonsBanner AndAlso tContentType = Enums.ContentType.TVSeason Then
            AddTopImage(Result.ImagesContainer.Banner, iCount, Enums.ModifierType.AllSeasonsBanner, DoOnlySeason)
            iCount += 1
            noTopImages = False
        End If
        If DoAllSeasonsLandscape AndAlso tContentType = Enums.ContentType.TVSeason Then
            AddTopImage(Result.ImagesContainer.Landscape, iCount, Enums.ModifierType.AllSeasonsLandscape, DoOnlySeason)
            iCount += 1
            noTopImages = False
        End If
        If DoSeasonPoster AndAlso tContentType = Enums.ContentType.TVSeason Then
            AddTopImage(Result.ImagesContainer.Poster, iCount, Enums.ModifierType.SeasonPoster, DoOnlySeason)
            iCount += 1
            noTopImages = False
        End If
        If DoSeasonFanart AndAlso tContentType = Enums.ContentType.TVSeason Then
            AddTopImage(Result.ImagesContainer.Fanart, iCount, Enums.ModifierType.SeasonFanart, DoOnlySeason)
            iCount += 1
            noTopImages = False
        End If
        If DoSeasonBanner AndAlso tContentType = Enums.ContentType.TVSeason Then
            AddTopImage(Result.ImagesContainer.Banner, iCount, Enums.ModifierType.SeasonBanner, DoOnlySeason)
            iCount += 1
            noTopImages = False
        End If
        If DoSeasonLandscape AndAlso tContentType = Enums.ContentType.TVSeason Then
            AddTopImage(Result.ImagesContainer.Landscape, iCount, Enums.ModifierType.SeasonLandscape, DoOnlySeason)
            iCount += 1
            noTopImages = False
        End If

        If DoMainExtrafanarts Then btnExtrafanarts.Enabled = True
        If DoMainExtrathumbs Then btnExtrathumbs.Enabled = True
        If DoSeasonBanner AndAlso Not tContentType = Enums.ContentType.TVSeason Then btnSeasonBanner.Enabled = True
        If DoSeasonFanart AndAlso Not tContentType = Enums.ContentType.TVSeason Then btnSeasonFanart.Enabled = True
        If DoSeasonLandscape AndAlso Not tContentType = Enums.ContentType.TVSeason Then btnSeasonLandscape.Enabled = True
        If DoSeasonPoster AndAlso Not tContentType = Enums.ContentType.TVSeason Then btnSeasonPoster.Enabled = True

        'If we don't have any TopImage we can hide the panel (this should only be True while Extrafanarts or Extrathumbs scraping)
        If Not noTopImages Then
            DoSelectTopImage(0, CType(pnlTopImage_Panel(0).Tag, iTag))
        Else
            pnlTopImages.Visible = False
        End If
    End Sub

    Private Sub DeselectAllListImages()
        currListImage = New iTag
        If pnlListImage_Panel Is Nothing Then Return
        Dim indices As IEnumerable(Of Integer) = If(UsesProgressiveThumbnails, _visibleCards.AsEnumerable(),
                                                    Enumerable.Range(0, pnlListImage_Panel.Length))
        For Each index In indices
            SetCardSelected(index, False)
        Next
    End Sub

    Private Sub SetCardSelected(index As Integer, selected As Boolean)
        Dim background = If(selected, Color.Gray, Color.White)
        Dim foreground = If(selected, Color.White, Color.Black)
        pnlListImage_Panel(index).BackColor = background
        For Each label In {lblListImage_DiscType(index), lblListImage_Language(index),
                           lblListImageList_Resolution(index), lblListImage_Scraper(index)}
            label.BackColor = background
            label.ForeColor = foreground
        Next
    End Sub

    Private Sub DeselectAllSubImages()
        btnSubImageDown.Enabled = False
        btnSubImageUp.Enabled = False
        currSubImage = New iTag
        currSubImageSelectedType = Enums.ModifierType.All
        If pnlSubImage_Panel IsNot Nothing Then
            For i As Integer = 0 To pnlSubImage_Panel.Count - 1
                pnlSubImage_Panel(i).BackColor = Color.White
                lblSubImage_Resolution(i).BackColor = Color.White
                lblSubImage_Resolution(i).ForeColor = Color.Black
                lblSubImage_Title(i).BackColor = Color.White
                lblSubImage_Title(i).ForeColor = Color.Black
            Next
        End If
    End Sub

    Private Sub DeselectAllTopImages()
        currTopImage = New iTag
        If pnlTopImage_Panel IsNot Nothing Then
            For i As Integer = 0 To pnlTopImage_Panel.Count - 1
                pnlTopImage_Panel(i).BackColor = Color.White
                lblTopImage_Resolution(i).BackColor = Color.White
                lblTopImage_Resolution(i).ForeColor = Color.Black
                lblTopImage_Title(i).BackColor = Color.White
                lblTopImage_Title(i).ForeColor = Color.Black
            Next
        End If
    End Sub
    ''' <summary>
    ''' Downloading fullsize images for preview in Edit Episode / Season / Show dialog
    ''' </summary>
    ''' <remarks>All other images will be downloaded while saving to DB</remarks>
    Private Sub DoneAndClose()
        btnOK.Enabled = False
        DeselectAllListImages()
        DeselectAllSubImages()
        DeselectAllTopImages()
        pnlImgSelectLeft.Enabled = False
        pnlImgSelectMain.Enabled = False
        pnlTopImages.Enabled = False
        pnlLoading.Visible = False

        CancelImageWorkers()

        While ImageWorkersBusy
            Application.DoEvents()
            Threading.Thread.Sleep(50)
        End While

        If _closeRequested Then Return

        lblStatus.Text = Master.eLang.GetString(952, "Downloading Fullsize Image(s)...")
        pbStatus.Style = ProgressBarStyle.Marquee
        lblStatus.Visible = True
        pbStatus.Visible = True

        'Banner
        Result.ImagesContainer.Banner.LoadAndCache(tContentType, True)

        'CharacterArt
        Result.ImagesContainer.CharacterArt.LoadAndCache(tContentType, True)

        'ClearArt
        Result.ImagesContainer.ClearArt.LoadAndCache(tContentType, True)

        'ClearLogo
        Result.ImagesContainer.ClearLogo.LoadAndCache(tContentType, True)

        'DiscArt
        Result.ImagesContainer.DiscArt.LoadAndCache(tContentType, True)

        'Extrafanarts
        For Each img As MediaContainers.Image In Result.ImagesContainer.Extrafanarts
            img.LoadAndCache(tContentType, True)
        Next

        'Extrathumbs
        For Each img As MediaContainers.Image In Result.ImagesContainer.Extrathumbs
            img.LoadAndCache(tContentType, True)
        Next

        'Fanart
        Result.ImagesContainer.Fanart.LoadAndCache(tContentType, True)

        'Keyart
        Result.ImagesContainer.Keyart.LoadAndCache(tContentType, True)

        'Landscape
        Result.ImagesContainer.Landscape.LoadAndCache(tContentType, True)

        'Poster
        Result.ImagesContainer.Poster.LoadAndCache(tContentType, True)

        If _closeRequested Then Return
        For index As Integer = 0 To Result.ImagesContainer.Extrathumbs.Count - 1
            Result.ImagesContainer.Extrathumbs(index).Index = index
        Next
        DialogResult = DialogResult.OK
    End Sub

    Private Sub DoSelectListImage(ByVal iIndex As Integer, ByVal tTag As iTag)
        DeselectAllListImages()
        SetCardSelected(iIndex, True)
        currListImage = tTag
    End Sub

    Private Sub DoSelectSubImage(ByVal iIndex As Integer, ByVal tTag As iTag)
        DeselectAllTopImages()
        For i As Integer = 0 To pnlSubImage_Panel.Count - 1
            pnlSubImage_Panel(i).BackColor = Color.White
            lblSubImage_Resolution(i).BackColor = Color.White
            lblSubImage_Resolution(i).ForeColor = Color.Black
            lblSubImage_Title(i).BackColor = Color.White
            lblSubImage_Title(i).ForeColor = Color.Black
        Next

        pnlSubImage_Panel(iIndex).BackColor = Color.Gray
        lblSubImage_Resolution(iIndex).BackColor = Color.Gray
        lblSubImage_Resolution(iIndex).ForeColor = Color.White
        lblSubImage_Title(iIndex).BackColor = Color.Gray
        lblSubImage_Title(iIndex).ForeColor = Color.White

        If tTag.ImageType = Enums.ModifierType.MainExtrathumbs Then
            If tTag.iIndex > 0 Then
                btnSubImageUp.Enabled = True
            Else
                btnSubImageUp.Enabled = False
            End If
            If tTag.iIndex < Result.ImagesContainer.Extrathumbs.Count - 1 Then
                btnSubImageDown.Enabled = True
            Else
                btnSubImageDown.Enabled = False
            End If
        Else
            btnSubImageDown.Enabled = False
            btnSubImageUp.Enabled = False
        End If

        currSubImage = tTag
        currSubImageSelectedType = tTag.ImageType
        If Not currListImageSelectedImageType = tTag.ImageType OrElse Not currListImageSelectedSeason = tTag.iSeason Then
            CreateListImages(tTag)
        End If
    End Sub

    Private Sub DoSelectTopImage(ByVal iIndex As Integer, ByVal tTag As iTag)
        DeselectAllSubImages()
        For i As Integer = 0 To pnlTopImage_Panel.Count - 1
            pnlTopImage_Panel(i).BackColor = Color.White
            lblTopImage_Resolution(i).BackColor = Color.White
            lblTopImage_Resolution(i).ForeColor = Color.Black
            lblTopImage_Title(i).BackColor = Color.White
            lblTopImage_Title(i).ForeColor = Color.Black
        Next

        pnlTopImage_Panel(iIndex).BackColor = Color.Gray
        lblTopImage_Resolution(iIndex).BackColor = Color.Gray
        lblTopImage_Resolution(iIndex).ForeColor = Color.White
        lblTopImage_Title(iIndex).BackColor = Color.Gray
        lblTopImage_Title(iIndex).ForeColor = Color.White

        currTopImage = tTag
        If Not currListImageSelectedImageType = tTag.ImageType Then
            CreateListImages(tTag)
        End If
    End Sub

    Private Function DownloadAllImages() As Boolean
        Dim iProgress As Integer = 1

        bwImgDownload.ReportProgress(If(DoEpisodeFanart, tSearchResultsContainer.EpisodeFanarts.Count, 0) +
                                     If(DoEpisodePoster, tSearchResultsContainer.EpisodePosters.Count, 0) +
                                        tSearchResultsContainer.MainBanners.Count +
                                        tSearchResultsContainer.MainCharacterArts.Count +
                                        tSearchResultsContainer.MainClearArts.Count +
                                        tSearchResultsContainer.MainClearLogos.Count +
                                        tSearchResultsContainer.MainDiscArts.Count +
                                        tSearchResultsContainer.MainFanarts.Count +
                                        tSearchResultsContainer.MainKeyarts.Count +
                                        tSearchResultsContainer.MainLandscapes.Count +
                                        tSearchResultsContainer.MainPosters.Count +
                                        tSearchResultsContainer.SeasonBanners.Where(Function(f) If(Not DoOnlySeason = -2, f.Season = DoOnlySeason, Not f.Season = DoOnlySeason)).Count +
                                        tSearchResultsContainer.SeasonFanarts.Where(Function(f) If(Not DoOnlySeason = -2, f.Season = DoOnlySeason, Not f.Season = DoOnlySeason)).Count +
                                        tSearchResultsContainer.SeasonLandscapes.Where(Function(f) If(Not DoOnlySeason = -2, f.Season = DoOnlySeason, Not f.Season = DoOnlySeason)).Count +
                                        tSearchResultsContainer.SeasonPosters.Where(Function(f) If(Not DoOnlySeason = -2, f.Season = DoOnlySeason, Not f.Season = DoOnlySeason)).Count, "max")

        'Main Posters
        If DoMainPoster OrElse DoAllSeasonsPoster Then
            DownloadCandidates(tSearchResultsContainer.MainPosters, "main posters", iProgress)
        End If
        LoadedMainPoster = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.AllSeasonsPoster)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.MainPoster)

        'Main Keyarts
        If DoMainKeyart Then
            DownloadCandidates(tSearchResultsContainer.MainKeyarts, "keyart", iProgress)
        End If
        LoadedMainKeyart = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.MainKeyart)

        'Main Banners
        If DoMainBanner OrElse DoAllSeasonsBanner Then
            DownloadCandidates(tSearchResultsContainer.MainBanners, "main banners", iProgress)
        End If
        LoadedMainBanner = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.AllSeasonsBanner)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.MainBanner)

        'Main CharacterArts
        If DoMainCharacterArt Then
            DownloadCandidates(tSearchResultsContainer.MainCharacterArts, "character art", iProgress)
        End If
        LoadedMainCharacterArt = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.MainCharacterArt)

        'Main ClearArts
        If DoMainClearArt Then
            DownloadCandidates(tSearchResultsContainer.MainClearArts, "clear art", iProgress)
        End If
        LoadedMainClearArt = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.MainClearArt)

        'Main ClearLogos
        If DoMainClearLogo Then
            DownloadCandidates(tSearchResultsContainer.MainClearLogos, "clear logos", iProgress)
        End If
        LoadedMainClearLogo = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.MainClearLogo)

        'Main Discarts
        If DoMainDiscArt Then
            DownloadCandidates(tSearchResultsContainer.MainDiscArts, "disc art", iProgress)
        End If
        LoadedMainDiscArt = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.MainDiscArt)

        'Main Landscapes
        If DoMainLandscape OrElse DoAllSeasonsLandscape Then
            DownloadCandidates(tSearchResultsContainer.MainLandscapes, "main landscapes", iProgress)
        End If
        LoadedMainLandscape = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.AllSeasonsLandscape)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.MainLandscape)

        'Main Fanarts
        If DoMainFanart OrElse DoMainExtrafanarts OrElse DoMainExtrathumbs OrElse DoAllSeasonsFanart OrElse DoEpisodeFanart OrElse DoSeasonFanart Then
            DownloadCandidates(tSearchResultsContainer.MainFanarts, "main fanarts", iProgress)
        End If
        LoadedMainFanart = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.AllSeasonsFanart)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.EpisodeFanart)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.MainExtrafanarts)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.MainExtrathumbs)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.MainFanart)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.SeasonFanart)

        'Season Banners
        If DoSeasonBanner OrElse DoAllSeasonsBanner Then
            DownloadCandidates(tSearchResultsContainer.SeasonBanners.Where(Function(f) If(Not DoOnlySeason = -2, f.Season = DoOnlySeason, Not f.Season = DoOnlySeason)), "season banners", iProgress)
        End If
        LoadedSeasonBanner = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.AllSeasonsBanner)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.SeasonBanner)

        'Season Fanarts
        If DoSeasonFanart OrElse DoAllSeasonsFanart Then
            DownloadCandidates(tSearchResultsContainer.SeasonFanarts.Where(Function(f) If(Not DoOnlySeason = -2, f.Season = DoOnlySeason, Not f.Season = DoOnlySeason)), "season fanarts", iProgress)
        End If
        LoadedSeasonFanart = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.AllSeasonsFanart)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.SeasonFanart)

        'Season Landscapes
        If DoSeasonLandscape OrElse DoAllSeasonsLandscape Then
            DownloadCandidates(tSearchResultsContainer.SeasonLandscapes.Where(Function(f) If(Not DoOnlySeason = -2, f.Season = DoOnlySeason, Not f.Season = DoOnlySeason)), "season landscapes", iProgress)
        End If
        LoadedSeasonLandscape = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.AllSeasonsLandscape)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.SeasonLandscape)

        'Season Posters
        If DoSeasonPoster OrElse DoAllSeasonsPoster Then
            DownloadCandidates(tSearchResultsContainer.SeasonPosters.Where(Function(f) If(Not DoOnlySeason = -2, f.Season = DoOnlySeason, Not f.Season = DoOnlySeason)), "season posters", iProgress)
        End If
        LoadedSeasonPoster = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.AllSeasonsPoster)
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.SeasonPoster)

        'Episode Fanarts
        If DoEpisodeFanart Then
            DownloadCandidates(tSearchResultsContainer.EpisodeFanarts, "episode fanarts", iProgress)
        End If
        LoadedEpisodeFanart = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.EpisodeFanart)

        'Episode Posters
        If DoEpisodePoster Then
            DownloadCandidates(tSearchResultsContainer.EpisodePosters, "episode posters", iProgress)
        End If
        LoadedEpisodePoster = True
        bwImgDownload.ReportProgress(iProgress, Enums.ModifierType.EpisodePoster)

        Return False
    End Function

    Private Sub DownloadCandidates(images As IEnumerable(Of MediaContainers.Image), group As String, ByRef progress As Integer)
        Dim candidates = images.ToList()
        If candidates.Count = 0 Then Return
        Dim elapsed = Stopwatch.StartNew()
        Dim totals As New MediaContainers.Image.PickerLoadTiming
        Dim nextProgress = progress
        Dim progressLock As New Object
        Dim token = _pickerCancellation.Token

        ' TV categories can overlap two independent transfers. Shared cache destinations and
        ' duplicate objects retain their original sequential load and write order.
        Dim tv = tContentType = Enums.ContentType.TV OrElse tContentType = Enums.ContentType.TVShow OrElse
                 tContentType = Enums.ContentType.TVSeason OrElse tContentType = Enums.ContentType.TVEpisode
        Dim cachePaths As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        Dim independent = tv AndAlso candidates.Count > 1 AndAlso candidates.Distinct().Count() = candidates.Count AndAlso
            candidates.SelectMany(Function(image) {image.CacheThumbPath, image.CacheOriginalPath}).
                Where(Function(path) Not String.IsNullOrEmpty(path)).All(Function(path) cachePaths.Add(path))
        Dim load As Action(Of MediaContainers.Image) =
            Sub(image)
                Dim timing As New MediaContainers.Image.PickerLoadTiming
                image.LoadForPicker(tContentType, False, True, token, timing)
                SyncLock progressLock
                    totals.NetworkTicks += timing.NetworkTicks
                    totals.ReadTicks += timing.ReadTicks
                    totals.WriteTicks += timing.WriteTicks
                    totals.DecodeTicks += timing.DecodeTicks
                    totals.NetworkRequests += timing.NetworkRequests
                    totals.FileReads += timing.FileReads
                    bwImgDownload.ReportProgress(nextProgress, "progress")
                    nextProgress += 1
                End SyncLock
            End Sub

        If independent Then
            Threading.Tasks.Parallel.ForEach(candidates, New Threading.Tasks.ParallelOptions With {
                .MaxDegreeOfParallelism = 2, .CancellationToken = token
            }, load)
        Else
            For Each image In candidates
                load(image)
            Next
        End If
        progress = nextProgress
        LogArtworkTiming(group, candidates.Count, totals, elapsed.ElapsedMilliseconds)
    End Sub

    Private Sub LogArtworkTiming(group As String, count As Integer, timing As MediaContainers.Image.PickerLoadTiming, elapsedMs As Long)
        Dim msPerTick = 1000.0 / Stopwatch.Frequency
        logger.Trace("[ImagePicker] Load content={0}; group={1}; items={2}; requests={3}; fileReads={4}; networkMs={5:F1}; cacheReadMs={6:F1}; cacheWriteMs={7:F1}; decodeMs={8:F1}; elapsedMs={9}",
                     tContentType, group, count, timing.NetworkRequests, timing.FileReads, timing.NetworkTicks * msPerTick,
                     timing.ReadTicks * msPerTick, timing.WriteTicks * msPerTick, timing.DecodeTicks * msPerTick, elapsedMs)
    End Sub

    Private Sub DownloadDefaultImages()
        Dim elapsed = Stopwatch.StartNew()
        Dim timing As New MediaContainers.Image.PickerLoadTiming
        Dim count As Integer
        Dim token = _pickerCancellation.Token

        'Episode Fanart
        If DoEpisodeFanart Then
            For Each tImg As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Episodes.OrderBy(Function(s) s.Season).OrderBy(Function(e) e.Episode)
                tImg.Fanart.LoadForPicker(tContentType, False, True, token, timing)
                count += 1
            Next
        End If

        'Episode Poster
        If DoEpisodePoster Then
            For Each tImg As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Episodes.OrderBy(Function(s) s.Season).OrderBy(Function(f) f.Episode)
                tImg.Poster.LoadForPicker(tContentType, False, True, token, timing)
                count += 1
            Next
        End If

        'Main Banner
        If DoMainBanner OrElse DoAllSeasonsBanner OrElse DoSeasonBanner Then
            Result.ImagesContainer.Banner.LoadForPicker(tContentType, False, True, token, timing)
            count += 1
        End If

        'Main CharacterArt
        If DoMainCharacterArt Then
            Result.ImagesContainer.CharacterArt.LoadForPicker(tContentType, False, True, token, timing)
            count += 1
        End If

        'Main ClearArt
        If DoMainClearArt Then
            Result.ImagesContainer.ClearArt.LoadForPicker(tContentType, False, True, token, timing)
            count += 1
        End If

        'Main ClearLogo
        If DoMainClearLogo Then
            Result.ImagesContainer.ClearLogo.LoadForPicker(tContentType, False, True, token, timing)
            count += 1
        End If

        'Main DiscArt
        If DoMainDiscArt Then
            Result.ImagesContainer.DiscArt.LoadForPicker(tContentType, False, True, token, timing)
            count += 1
        End If

        'Main Extrafanarts
        If DoMainExtrafanarts Then
            For Each tImg In Result.ImagesContainer.Extrafanarts
                tImg.LoadForPicker(tContentType, False, True, token, timing)
                count += 1
            Next
        End If

        'Main Extrathumbs
        If DoMainExtrathumbs Then
            For Each tImg In Result.ImagesContainer.Extrathumbs
                tImg.LoadForPicker(tContentType, False, True, token, timing)
                count += 1
            Next
        End If

        'Main Fanart
        If DoMainFanart OrElse DoAllSeasonsFanart OrElse DoEpisodeFanart OrElse DoSeasonFanart Then
            Result.ImagesContainer.Fanart.LoadForPicker(tContentType, False, True, token, timing)
            count += 1
        End If

        'Main Keyart
        If DoMainKeyart Then
            Result.ImagesContainer.Keyart.LoadForPicker(tContentType, False, True, token, timing)
            count += 1
        End If

        'Main Landscape
        If DoMainLandscape OrElse DoAllSeasonsLandscape OrElse DoSeasonLandscape Then
            Result.ImagesContainer.Landscape.LoadForPicker(tContentType, False, True, token, timing)
            count += 1
        End If

        'Main Poster
        If DoMainPoster OrElse DoAllSeasonsPoster OrElse DoEpisodePoster OrElse DoSeasonPoster Then
            Result.ImagesContainer.Poster.LoadForPicker(tContentType, False, True, token, timing)
            count += 1
        End If

        'Season Banner
        If DoSeasonBanner Then
            For Each tImg As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.OrderBy(Function(s) s.Season)
                tImg.Banner.LoadForPicker(tContentType, False, True, token, timing)
                count += 1
            Next
        End If

        'Season Fanart
        If DoSeasonFanart Then
            For Each tImg As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.OrderBy(Function(s) s.Season)
                tImg.Fanart.LoadForPicker(tContentType, False, True, token, timing)
                count += 1
            Next
        End If

        'Season Landscape
        If DoSeasonLandscape Then
            For Each tImg As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.OrderBy(Function(s) s.Season)
                tImg.Landscape.LoadForPicker(tContentType, False, True, token, timing)
                count += 1
            Next
        End If

        'Season Poster
        If DoSeasonPoster Then
            For Each tImg As MediaContainers.EpisodeOrSeasonImagesContainer In Result.Seasons.OrderBy(Function(s) s.Season)
                tImg.Poster.LoadForPicker(tContentType, False, True, token, timing)
                count += 1
            Next
        End If
        LogArtworkTiming("defaults", count, timing, elapsed.ElapsedMilliseconds)
    End Sub

    Private Sub FillListImages(ByRef tTag As iTag)
        Dim timing = If(tContentType = Enums.ContentType.Movie AndAlso logger.IsTraceEnabled, Stopwatch.StartNew(), Nothing)
        pnlLoading.Visible = False
        Dim index As Integer
        For Each candidate In GetListCandidates(tTag)
            AddListImage(candidate.Image, index, candidate.ImageType, candidate.iSeason)
            index += 1
        Next
        If timing IsNot Nothing Then
            logger.Trace("[ImageCache] Movie list population type={0}; items={1}; elapsedMs={2}", tTag.ImageType, index, timing.ElapsedMilliseconds)
        End If
    End Sub

    Private Iterator Function GetListCandidates(tag As iTag) As IEnumerable(Of iTag)
        Dim iSeason = tag.iSeason
        Dim images As IEnumerable(Of MediaContainers.Image)
        Dim fallback As IEnumerable(Of MediaContainers.Image) = Nothing
        Select Case tag.ImageType
            Case Enums.ModifierType.AllSeasonsBanner
                images = tSearchResultsContainer.SeasonBanners.Where(Function(f) f.Season = -1)
                fallback = tSearchResultsContainer.MainBanners
                iSeason = -1
            Case Enums.ModifierType.AllSeasonsFanart
                images = tSearchResultsContainer.SeasonFanarts.Where(Function(f) f.Season = -1)
                fallback = tSearchResultsContainer.MainFanarts
                iSeason = -1
            Case Enums.ModifierType.AllSeasonsLandscape
                images = tSearchResultsContainer.SeasonLandscapes.Where(Function(f) f.Season = -1)
                fallback = tSearchResultsContainer.MainLandscapes
                iSeason = -1
            Case Enums.ModifierType.AllSeasonsPoster
                images = tSearchResultsContainer.SeasonPosters.Where(Function(f) f.Season = -1)
                fallback = tSearchResultsContainer.MainPosters
                iSeason = -1
            Case Enums.ModifierType.EpisodeFanart
                images = tSearchResultsContainer.EpisodeFanarts
                fallback = tSearchResultsContainer.MainFanarts
                iSeason = -2
            Case Enums.ModifierType.EpisodePoster
                images = tSearchResultsContainer.EpisodePosters
            Case Enums.ModifierType.MainBanner
                images = tSearchResultsContainer.MainBanners
            Case Enums.ModifierType.MainCharacterArt
                images = tSearchResultsContainer.MainCharacterArts
            Case Enums.ModifierType.MainClearArt
                images = tSearchResultsContainer.MainClearArts
            Case Enums.ModifierType.MainClearLogo
                images = tSearchResultsContainer.MainClearLogos
            Case Enums.ModifierType.MainDiscArt
                images = tSearchResultsContainer.MainDiscArts
            Case Enums.ModifierType.MainExtrafanarts
                images = tSearchResultsContainer.MainFanarts
            Case Enums.ModifierType.MainExtrathumbs
                images = tSearchResultsContainer.MainFanarts
            Case Enums.ModifierType.MainFanart
                images = tSearchResultsContainer.MainFanarts
            Case Enums.ModifierType.MainKeyart
                images = tSearchResultsContainer.MainKeyarts
            Case Enums.ModifierType.MainLandscape
                images = tSearchResultsContainer.MainLandscapes
            Case Enums.ModifierType.MainPoster
                images = tSearchResultsContainer.MainPosters
            Case Enums.ModifierType.SeasonBanner
                images = tSearchResultsContainer.SeasonBanners.Where(Function(f) f.Season = iSeason)
            Case Enums.ModifierType.SeasonFanart
                images = tSearchResultsContainer.SeasonFanarts.Where(Function(f) f.Season = iSeason)
                fallback = tSearchResultsContainer.MainFanarts
            Case Enums.ModifierType.SeasonLandscape
                images = tSearchResultsContainer.SeasonLandscapes.Where(Function(f) f.Season = iSeason)
            Case Enums.ModifierType.SeasonPoster
                images = tSearchResultsContainer.SeasonPosters.Where(Function(f) f.Season = iSeason)
            Case Else
                Return
        End Select
        For Each art In images
            Yield New iTag With {.Image = art, .ImageType = tag.ImageType, .iSeason = -2}
        Next
        If fallback IsNot Nothing Then
            For Each art In fallback
                Yield New iTag With {.Image = art, .ImageType = tag.ImageType, .iSeason = iSeason}
            Next
        End If
    End Function

    Public Sub GetPreferredImages()
        Dim current = tDBElement.ImagesContainer
        If _preserveMovieArtwork Then
            tPreferredImagesContainer = New MediaContainers.PreferredImagesContainer With {
                .ImagesContainer = current
            }
            Result.ImagesContainer = New MediaContainers.ImagesContainer With {
                .Banner = current.Banner, .ClearArt = current.ClearArt, .ClearLogo = current.ClearLogo,
                .DiscArt = current.DiscArt, .Fanart = current.Fanart, .Keyart = current.Keyart,
                .Landscape = current.Landscape, .Poster = current.Poster,
                .Extrafanarts = current.Extrafanarts.ToList(), .Extrathumbs = current.Extrathumbs.OrderBy(Function(f) f.Index).ToList()
            }
            Return
        End If
        ' Keep the ranked suggestions available for the explicit Restore Preferred
        ' action. The dialog starts with the existing selection for every occupied slot.
        tPreferredImagesContainer = Images.GetPreferredImagesContainer(tDBElement, tSearchResultsContainer, tScrapeModifiers)
        Dim preferred = tPreferredImagesContainer.ImagesContainer
        Result.ImagesContainer.Banner = InitialArtwork(current.Banner, preferred.Banner)
        Result.ImagesContainer.CharacterArt = InitialArtwork(current.CharacterArt, preferred.CharacterArt)
        Result.ImagesContainer.ClearArt = InitialArtwork(current.ClearArt, preferred.ClearArt)
        Result.ImagesContainer.ClearLogo = InitialArtwork(current.ClearLogo, preferred.ClearLogo)
        Result.ImagesContainer.DiscArt = InitialArtwork(current.DiscArt, preferred.DiscArt)
        With Master.eSettings
            Select Case tContentType
                Case Enums.ContentType.Movie
                    If current.Extrafanarts.Count > 0 Then
                        Result.ImagesContainer.Extrafanarts.AddRange(current.Extrafanarts)
                    ElseIf .MovieExtrafanartsPreselect OrElse .MovieExtrafanartsKeepExisting Then
                        Result.ImagesContainer.Extrafanarts.AddRange(preferred.Extrafanarts)
                    End If
                    If current.Extrathumbs.Count > 0 Then
                        Result.ImagesContainer.Extrathumbs.AddRange(current.Extrathumbs.OrderBy(Function(f) f.Index))
                    ElseIf .MovieExtrathumbsPreselect OrElse .MovieExtrathumbsKeepExisting Then
                        Result.ImagesContainer.Extrathumbs.AddRange(preferred.Extrathumbs.OrderBy(Function(f) f.Index))
                    End If
                Case Enums.ContentType.TV, Enums.ContentType.TVShow
                    If current.Extrafanarts.Count > 0 Then
                        Result.ImagesContainer.Extrafanarts.AddRange(current.Extrafanarts)
                    ElseIf .TVShowExtrafanartsPreselect OrElse .TVShowExtrafanartsKeepExisting Then
                        Result.ImagesContainer.Extrafanarts.AddRange(preferred.Extrafanarts)
                    End If
            End Select
        End With
        Result.ImagesContainer.Fanart = InitialArtwork(current.Fanart, preferred.Fanart)
        Result.ImagesContainer.Keyart = InitialArtwork(current.Keyart, preferred.Keyart)
        Result.ImagesContainer.Landscape = InitialArtwork(current.Landscape, preferred.Landscape)
        Result.ImagesContainer.Poster = InitialArtwork(current.Poster, preferred.Poster)

        ' The preferred lists are generated in library order. Keep each child's
        ' selection independent of both the library and the ranked defaults.
        For index As Integer = 0 To tPreferredImagesContainer.Seasons.Count - 1
            Dim tSeason = tPreferredImagesContainer.Seasons(index)
            Dim existing = tDBElement.Seasons(index).ImagesContainer
            Result.Seasons.Add(New MediaContainers.EpisodeOrSeasonImagesContainer With {
                               .Banner = InitialArtwork(existing.Banner, tSeason.Banner),
                               .Fanart = InitialArtwork(existing.Fanart, tSeason.Fanart),
                               .Landscape = InitialArtwork(existing.Landscape, tSeason.Landscape),
                               .Poster = InitialArtwork(existing.Poster, tSeason.Poster),
                               .Season = tSeason.Season})
        Next
        For index As Integer = 0 To tPreferredImagesContainer.Episodes.Count - 1
            Dim tEpisode = tPreferredImagesContainer.Episodes(index)
            Dim existing = tDBElement.Episodes(index).ImagesContainer
            Result.Episodes.Add(New MediaContainers.EpisodeOrSeasonImagesContainer With {
                                .Fanart = InitialArtwork(existing.Fanart, tEpisode.Fanart),
                                .Poster = InitialArtwork(existing.Poster, tEpisode.Poster),
                                .Season = tEpisode.Season,
                                .Episode = tEpisode.Episode})
        Next
    End Sub

    Private Shared Function InitialArtwork(current As MediaContainers.Image, preferred As MediaContainers.Image) As MediaContainers.Image
        If current IsNot Nothing AndAlso (current.LocalFilePathSpecified OrElse
            Not String.IsNullOrEmpty(current.URLOriginal) OrElse
            current.ImageOriginal.HasMemoryStream OrElse current.ImageOriginal.Image IsNot Nothing OrElse
            System.IO.File.Exists(current.CacheOriginalPath)) Then Return current
        Return preferred
    End Function

    Private Sub lblAnyImage_DoubleClick(sender As Object, e As EventArgs)
        PreviewArtwork(DirectCast(DirectCast(sender, Label).Tag, iTag).Image)
    End Sub

    Private Sub lblListImage_MouseDown(sender As Object, e As MouseEventArgs)
        Dim source = TryCast(sender, Label)
        If GetCurrentListImageButton(source) Is Nothing Then Return
        Dim tag = DirectCast(source.Tag, iTag)
        DoSelectListImage(tag.iIndex, tag)
        cmnuListImageSelectAll.Enabled = currSubImageSelectedType = Enums.ModifierType.MainExtrafanarts OrElse currSubImageSelectedType = Enums.ModifierType.MainExtrathumbs
    End Sub

    Private Sub lblListImage_MouseEnter(sender As Object, e As EventArgs)
        Dim button = GetCurrentListImageButton(TryCast(sender, Label))
        If button IsNot Nothing Then button.Visible = True
    End Sub

    Private Sub lblSubImage_MouseDown(sender As Object, e As MouseEventArgs)
        DoSelectSubImage(Convert.ToInt32(DirectCast(sender, Label).Name), DirectCast(DirectCast(sender, Label).Tag, iTag))
        cmnuSubImageRemoveAll.Enabled = currSubImageSelectedType = Enums.ModifierType.MainExtrafanarts OrElse currSubImageSelectedType = Enums.ModifierType.MainExtrathumbs
    End Sub

    Private Sub lblTopImage_MouseDown(sender As Object, e As MouseEventArgs)
        DoSelectTopImage(Convert.ToInt32(DirectCast(sender, Label).Name), DirectCast(DirectCast(sender, Label).Tag, iTag))
    End Sub

    Private Sub MouseWheelEvent(ByVal sender As Object, ByVal e As MouseEventArgs)
        Dim vScrollPosition As Integer = pnlImgSelectMain.VerticalScroll.Value
        vScrollPosition -= Math.Sign(e.Delta) * 50
        vScrollPosition = Math.Max(0, vScrollPosition)
        vScrollPosition = Math.Min(vScrollPosition, pnlImgSelectMain.VerticalScroll.Maximum)
        pnlImgSelectMain.AutoScrollPosition = New Point(pnlImgSelectMain.AutoScrollPosition.X, vScrollPosition)
        pnlImgSelectMain.Invalidate()
        ThumbnailViewportChanged(sender, e)
    End Sub

    Private Sub pbAnyImage_DoubleClick(sender As Object, e As EventArgs)
        PreviewArtwork(DirectCast(DirectCast(sender, PictureBox).Tag, iTag).Image)
    End Sub

    Private Sub pbSelect_Click(sender As Object, e As EventArgs)
        Dim button = TryCast(sender, PictureBox)
        If button IsNot Nothing AndAlso GetCurrentListImageButton(button) Is button Then
            SetImage(DirectCast(button.Tag, iTag))
        End If
    End Sub

    Private Sub pbListImage_MouseDown(sender As Object, e As MouseEventArgs)
        Dim source = TryCast(sender, PictureBox)
        If GetCurrentListImageButton(source) Is Nothing Then Return
        Dim tag = DirectCast(source.Tag, iTag)
        DoSelectListImage(tag.iIndex, tag)
        cmnuListImageSelectAll.Enabled = currSubImageSelectedType = Enums.ModifierType.MainExtrafanarts OrElse currSubImageSelectedType = Enums.ModifierType.MainExtrathumbs
    End Sub

    Private Sub pbListImage_MouseEnter(sender As Object, e As EventArgs)
        Dim button = GetCurrentListImageButton(TryCast(sender, PictureBox))
        If button IsNot Nothing Then button.Visible = True
    End Sub

    Private Sub pbSubImage_MouseDown(sender As Object, e As MouseEventArgs)
        DoSelectSubImage(Convert.ToInt32(DirectCast(sender, PictureBox).Name), DirectCast(DirectCast(sender, PictureBox).Tag, iTag))
        cmnuSubImageRemoveAll.Enabled = currSubImageSelectedType = Enums.ModifierType.MainExtrafanarts OrElse currSubImageSelectedType = Enums.ModifierType.MainExtrathumbs
    End Sub

    Private Sub pbTopImage_MouseDown(sender As Object, e As MouseEventArgs)
        DoSelectTopImage(Convert.ToInt32(DirectCast(sender, PictureBox).Name), DirectCast(DirectCast(sender, PictureBox).Tag, iTag))
    End Sub

    Private Sub pnlAnyImage_DoubleClick(sender As Object, e As EventArgs)
        PreviewArtwork(DirectCast(DirectCast(sender, Panel).Tag, iTag).Image)
    End Sub

    Private Async Sub PreviewArtwork(art As MediaContainers.Image)
        If _previewing IsNot Nothing OrElse _closeRequested Then Return
        _previewing = art
        Cursor.Current = Cursors.WaitCursor
        Try
            Dim conflicting = _thumbnailLoads.Where(Function(entry) SharesArtworkSource(art, entry.Key)).
                Select(Function(entry) entry.Value).ToList()
            For Each request In conflicting
                request.Cancellation.Cancel()
            Next
            Await Task.WhenAll(conflicting.Select(Function(request) request.Completion))
            If _closeRequested OrElse _pickerCancellation.IsCancellationRequested OrElse IsDisposed Then Return
            art.LoadAndCache(tContentType, True, True)
            If art.ImageOriginal.Image IsNot Nothing Then dlgImageViewer.ShowDialog(art.ImageOriginal.Image)
        Catch ex As Exception
            logger.Warn(ex, "[ImagePicker] Unable to preview artwork")
        Finally
            _previewing = Nothing
            Cursor.Current = Cursors.Default
            If UsesProgressiveThumbnails Then UpdateThumbnailViewport()
        End Try
    End Sub

    Private Sub pnlListImage_MouseDown(sender As Object, e As MouseEventArgs)
        Dim source = TryCast(sender, Panel)
        If GetCurrentListImageButton(source) Is Nothing Then Return
        Dim tag = DirectCast(source.Tag, iTag)
        DoSelectListImage(tag.iIndex, tag)
        cmnuListImageSelectAll.Enabled = currSubImageSelectedType = Enums.ModifierType.MainExtrafanarts OrElse currSubImageSelectedType = Enums.ModifierType.MainExtrathumbs
    End Sub

    Private Sub pnlListImage_MouseEnter(sender As Object, e As EventArgs)
        Dim button = GetCurrentListImageButton(TryCast(sender, Panel))
        If button IsNot Nothing Then button.Visible = True
    End Sub

    Private Sub pnlListImage_MouseLeave(sender As Object, e As EventArgs)
        Dim button = GetCurrentListImageButton(TryCast(sender, Panel))
        If button IsNot Nothing Then button.Visible = False
    End Sub

    Private Function GetCurrentListImageButton(ByVal source As Control) As PictureBox
        If _closeRequested OrElse Disposing OrElse IsDisposed Then Return Nothing
        If source Is Nothing OrElse source.Disposing OrElse source.IsDisposed OrElse
            Not TypeOf source.Tag Is iTag Then
            Return IgnoreListImageEvent("invalid sender or tag", -1)
        End If

        Dim index = DirectCast(source.Tag, iTag).iIndex
        If pnlListImage_Panel Is Nothing OrElse pbListImage_Select Is Nothing OrElse
            index < 0 OrElse index >= pnlListImage_Panel.Length OrElse index >= pbListImage_Select.Length Then
            Return IgnoreListImageEvent("index outside current list", index)
        End If

        Dim panel = pnlListImage_Panel(index)
        Dim button = pbListImage_Select(index)
        If panel Is Nothing OrElse panel.Disposing OrElse panel.IsDisposed OrElse
            panel.Parent IsNot pnlImgSelectMain OrElse
            (source IsNot panel AndAlso source.Parent IsNot panel) OrElse
            button Is Nothing OrElse button.Disposing OrElse button.IsDisposed OrElse
            button.Parent IsNot panel Then
            Return IgnoreListImageEvent("stale or incomplete list item", index)
        End If

        Return button
    End Function

    Private Function IgnoreListImageEvent(ByVal reason As String, ByVal index As Integer) As PictureBox
        If Not _invalidListImageEventLogged Then
            _invalidListImageEventLogged = True
            logger.Warn("[dlgImgSelect] Ignoring image-list event: {0} (index {1}).", reason, index)
        End If
        Return Nothing
    End Function

    Private Sub pnlSubImage_MouseDown(sender As Object, e As MouseEventArgs)
        DoSelectSubImage(Convert.ToInt32(DirectCast(sender, Panel).Name), DirectCast(DirectCast(sender, Panel).Tag, iTag))
        cmnuSubImageRemoveAll.Enabled = currSubImageSelectedType = Enums.ModifierType.MainExtrafanarts OrElse currSubImageSelectedType = Enums.ModifierType.MainExtrathumbs
    End Sub

    Private Sub pnlTopImage_MouseDown(sender As Object, e As MouseEventArgs)
        DoSelectTopImage(Convert.ToInt32(DirectCast(sender, Panel).Name), DirectCast(DirectCast(sender, Panel).Tag, iTag))
    End Sub

    Private Sub RefreshSubImage(ByVal tTag As iTag)
        If pnlSubImages.Controls.Count > 0 Then
            For iIndex As Integer = 0 To pnlSubImage_Panel.Count - 1
                If DirectCast(pnlSubImage_Panel(iIndex).Tag, iTag).ImageType = tTag.ImageType AndAlso DirectCast(pnlSubImage_Panel(iIndex).Tag, iTag).iSeason = tTag.iSeason Then
                    If pnlSubImage_Panel(iIndex) IsNot Nothing AndAlso pnlSubImage_Panel(iIndex).Contains(pbSubImage_Image(iIndex)) Then
                        'tTag = CreateTag(tTag.Image, tTag.ImageType)
                        lblSubImage_Resolution(iIndex).Text = tTag.strResolution
                        pnlSubImage_Panel(iIndex).Tag = tTag
                        pbSubImage_Image(iIndex).Tag = tTag
                        lblSubImage_Title(iIndex).Tag = tTag
                        lblSubImage_Resolution(iIndex).Tag = tTag
                        pbSubImage_Image(iIndex).Image = If(tTag.Image.ImageThumb.Image IsNot Nothing, tTag.Image.ImageThumb.Image,
                            If(tTag.Image.ImageOriginal.Image IsNot Nothing, tTag.Image.ImageOriginal.Image, Nothing))
                    End If
                End If
            Next
        End If
        If UsesProgressiveThumbnails AndAlso tTag.ImageType = currListImageSelectedImageType AndAlso tTag.iSeason = currListImageSelectedSeason Then
            _categoryDefault = tTag.Image
            UpdateThumbnailViewport()
        End If
    End Sub

    Private Sub RefreshTopImage(ByVal tTag As iTag)
        If pnlTopImages.Controls.Count > 0 Then
            For iIndex As Integer = 0 To pnlTopImage_Panel.Count - 1
                If DirectCast(pnlTopImage_Panel(iIndex).Tag, iTag).ImageType = tTag.ImageType Then
                    If pnlTopImage_Panel(iIndex) IsNot Nothing AndAlso pnlTopImage_Panel(iIndex).Contains(pbTopImage_Image(iIndex)) Then
                        'tTag = CreateTag(tTag.Image, tTag.ImageType)
                        lblTopImage_Resolution(iIndex).Text = tTag.strResolution
                        pnlTopImage_Panel(iIndex).Tag = tTag
                        pbTopImage_Image(iIndex).Tag = tTag
                        lblTopImage_Title(iIndex).Tag = tTag
                        lblTopImage_Resolution(iIndex).Tag = tTag
                        pbTopImage_Image(iIndex).Image = If(tTag.Image.ImageThumb.Image IsNot Nothing, tTag.Image.ImageThumb.Image,
                            If(tTag.Image.ImageOriginal.Image IsNot Nothing, tTag.Image.ImageOriginal.Image, Nothing))
                    End If
                End If
            Next
        End If
        If UsesProgressiveThumbnails AndAlso tTag.ImageType = currListImageSelectedImageType Then
            _categoryDefault = tTag.Image
            UpdateThumbnailViewport()
        End If
    End Sub

    Private Sub ReorderListImages()
        iListImage_NextLeft = iListImage_DistanceLeft
        iListImage_NextTop = iListImage_DistanceTop

        If pnlImgSelectMain.Controls.Count > 0 Then
            pnlImgSelectMain.SuspendLayout()
            pnlImgSelectMain.AutoScrollPosition = New Point With {.X = 0, .Y = 0}
            For iIndex As Integer = 0 To pnlListImage_Panel.Count - 1
                If pnlListImage_Panel(iIndex) IsNot Nothing Then
                    pnlListImage_Panel(iIndex).Left = iListImage_NextLeft
                    pnlListImage_Panel(iIndex).Top = iListImage_NextTop

                    If iListImage_NextLeft + iListImage_Size_Panel.Width + iListImage_DistanceLeft + iListImage_Size_Panel.Width > pnlImgSelectMain.Width - 20 Then
                        iListImage_NextLeft = iListImage_DistanceLeft
                        iListImage_NextTop = iListImage_NextTop + iListImage_Size_Panel.Height + iListImage_DistanceTop
                    Else
                        iListImage_NextLeft = iListImage_NextLeft + iListImage_Size_Panel.Width + iListImage_DistanceLeft
                    End If
                End If
            Next
            pnlImgSelectMain.ResumeLayout()
            pnlImgSelectMain.Update()
        End If
    End Sub

    Private Sub ReorderSubImages()
        iSubImage_NextTop = iSubImage_DistanceTop

        If pnlSubImages.Controls.Count > 0 Then
            pnlSubImages.SuspendLayout()
            pnlSubImages.AutoScrollPosition = New Point With {.X = 0, .Y = 0}
            For iIndex As Integer = 0 To pnlSubImage_Panel.Count - 1
                If pnlSubImage_Panel(iIndex) IsNot Nothing Then
                    pnlSubImage_Panel(iIndex).Left = iSubImage_DistanceLeft
                    pnlSubImage_Panel(iIndex).Top = iSubImage_NextTop

                    iSubImage_NextTop = iSubImage_NextTop + iSubImage_Size_Panel.Height + iSubImage_DistanceTop
                End If
            Next
            pnlSubImages.ResumeLayout()
            pnlSubImages.Update()
        End If
    End Sub

    Private Sub SetImage(ByVal tTag As iTag)
        Select Case tTag.ImageType
            Case Enums.ModifierType.AllSeasonsBanner, Enums.ModifierType.SeasonBanner
                If tContentType = Enums.ContentType.TV Then
                    Result.Seasons.FirstOrDefault(Function(s) s.Season = tTag.iSeason).Banner = tTag.Image
                    RefreshSubImage(tTag)
                ElseIf tContentType = Enums.ContentType.TVSeason Then
                    Result.ImagesContainer.Banner = tTag.Image
                    RefreshTopImage(tTag)
                End If
            Case Enums.ModifierType.AllSeasonsFanart, Enums.ModifierType.SeasonFanart
                If tContentType = Enums.ContentType.TV Then
                    Result.Seasons.FirstOrDefault(Function(s) s.Season = tTag.iSeason).Fanart = tTag.Image
                    RefreshSubImage(tTag)
                ElseIf tContentType = Enums.ContentType.TVSeason Then
                    Result.ImagesContainer.Fanart = tTag.Image
                    RefreshTopImage(tTag)
                End If
            Case Enums.ModifierType.AllSeasonsLandscape, Enums.ModifierType.SeasonLandscape
                If tContentType = Enums.ContentType.TV Then
                    Result.Seasons.FirstOrDefault(Function(s) s.Season = tTag.iSeason).Landscape = tTag.Image
                    RefreshSubImage(tTag)
                ElseIf tContentType = Enums.ContentType.TVSeason Then
                    Result.ImagesContainer.Landscape = tTag.Image
                    RefreshTopImage(tTag)
                End If
            Case Enums.ModifierType.AllSeasonsPoster, Enums.ModifierType.SeasonPoster
                If tContentType = Enums.ContentType.TV Then
                    Result.Seasons.FirstOrDefault(Function(s) s.Season = tTag.iSeason).Poster = tTag.Image
                    RefreshSubImage(tTag)
                ElseIf tContentType = Enums.ContentType.TVSeason Then
                    Result.ImagesContainer.Poster = tTag.Image
                    RefreshTopImage(tTag)
                End If
            Case Enums.ModifierType.EpisodeFanart
                Result.ImagesContainer.Fanart = tTag.Image
                RefreshTopImage(tTag)
            Case Enums.ModifierType.EpisodePoster
                Result.ImagesContainer.Poster = tTag.Image
                RefreshTopImage(tTag)
            Case Enums.ModifierType.MainBanner
                Result.ImagesContainer.Banner = tTag.Image
                RefreshTopImage(tTag)
            Case Enums.ModifierType.MainCharacterArt
                Result.ImagesContainer.CharacterArt = tTag.Image
                RefreshTopImage(tTag)
            Case Enums.ModifierType.MainClearArt
                Result.ImagesContainer.ClearArt = tTag.Image
                RefreshTopImage(tTag)
            Case Enums.ModifierType.MainClearLogo
                Result.ImagesContainer.ClearLogo = tTag.Image
                RefreshTopImage(tTag)
            Case Enums.ModifierType.MainDiscArt
                Result.ImagesContainer.DiscArt = tTag.Image
                RefreshTopImage(tTag)
            Case Enums.ModifierType.MainExtrafanarts
                AddExtraImage(tTag)
            Case Enums.ModifierType.MainExtrathumbs
                AddExtraImage(tTag)
            Case Enums.ModifierType.MainFanart
                Result.ImagesContainer.Fanart = tTag.Image
                RefreshTopImage(tTag)
            Case Enums.ModifierType.MainKeyart
                Result.ImagesContainer.Keyart = tTag.Image
                RefreshTopImage(tTag)
            Case Enums.ModifierType.MainLandscape
                Result.ImagesContainer.Landscape = tTag.Image
                RefreshTopImage(tTag)
            Case Enums.ModifierType.MainPoster
                Result.ImagesContainer.Poster = tTag.Image
                RefreshTopImage(tTag)
        End Select
    End Sub

    Private Sub SetParameters()
        Dim noSubImages As Boolean = True

        Select Case tContentType
            Case Enums.ContentType.Movie
                DoMainBanner = tScrapeModifiers.MainBanner AndAlso Master.eSettings.MovieBannerAnyEnabled
                DoMainClearArt = tScrapeModifiers.MainClearArt AndAlso Master.eSettings.MovieClearArtAnyEnabled
                DoMainClearLogo = tScrapeModifiers.MainClearLogo AndAlso Master.eSettings.MovieClearLogoAnyEnabled
                DoMainDiscArt = tScrapeModifiers.MainDiscArt AndAlso Master.eSettings.MovieDiscArtAnyEnabled
                DoMainExtrafanarts = tScrapeModifiers.MainExtrafanarts AndAlso Master.eSettings.MovieExtrafanartsAnyEnabled
                DoMainExtrathumbs = tScrapeModifiers.MainExtrathumbs AndAlso Master.eSettings.MovieExtrathumbsAnyEnabled
                DoMainFanart = tScrapeModifiers.MainFanart AndAlso Master.eSettings.MovieFanartAnyEnabled
                DoMainKeyart = tScrapeModifiers.MainKeyart AndAlso Master.eSettings.MovieKeyartAnyEnabled
                DoMainLandscape = tScrapeModifiers.MainLandscape AndAlso Master.eSettings.MovieLandscapeAnyEnabled
                DoMainPoster = tScrapeModifiers.MainPoster AndAlso Master.eSettings.MoviePosterAnyEnabled
                If DoMainExtrafanarts OrElse DoMainExtrathumbs Then noSubImages = False
            Case Enums.ContentType.MovieSet
                DoMainBanner = tScrapeModifiers.MainBanner AndAlso Master.eSettings.MovieSetBannerAnyEnabled
                DoMainClearArt = tScrapeModifiers.MainClearArt AndAlso Master.eSettings.MovieSetClearArtAnyEnabled
                DoMainClearLogo = tScrapeModifiers.MainClearLogo AndAlso Master.eSettings.MovieSetClearLogoAnyEnabled
                DoMainDiscArt = tScrapeModifiers.MainDiscArt AndAlso Master.eSettings.MovieSetDiscArtAnyEnabled
                DoMainFanart = tScrapeModifiers.MainFanart AndAlso Master.eSettings.MovieSetFanartAnyEnabled
                DoMainKeyart = tScrapeModifiers.MainKeyart AndAlso Master.eSettings.MovieSetKeyartAnyEnabled
                DoMainLandscape = tScrapeModifiers.MainLandscape AndAlso Master.eSettings.MovieSetLandscapeAnyEnabled
                DoMainPoster = tScrapeModifiers.MainPoster AndAlso Master.eSettings.MovieSetPosterAnyEnabled
            Case Enums.ContentType.TV
                DoAllSeasonsBanner = tScrapeModifiers.AllSeasonsBanner AndAlso Master.eSettings.TVAllSeasonsBannerAnyEnabled
                DoAllSeasonsFanart = tScrapeModifiers.AllSeasonsFanart AndAlso Master.eSettings.TVAllSeasonsFanartAnyEnabled
                DoAllSeasonsLandscape = tScrapeModifiers.AllSeasonsLandscape AndAlso Master.eSettings.TVAllSeasonsLandscapeAnyEnabled
                DoAllSeasonsPoster = tScrapeModifiers.AllSeasonsPoster AndAlso Master.eSettings.TVAllSeasonsPosterAnyEnabled
                'DoEpisodeFanart = tScrapeModifiers.EpisodeFanart AndAlso Master.eSettings.TVEpisodeFanartAnyEnabled
                'DoEpisodePoster = tScrapeModifiers.EpisodePoster AndAlso Master.eSettings.TVEpisodePosterAnyEnabled
                DoMainBanner = tScrapeModifiers.MainBanner AndAlso Master.eSettings.TVShowBannerAnyEnabled
                DoMainCharacterArt = tScrapeModifiers.MainCharacterArt AndAlso Master.eSettings.TVShowCharacterArtAnyEnabled
                DoMainClearArt = tScrapeModifiers.MainClearArt AndAlso Master.eSettings.TVShowClearArtAnyEnabled
                DoMainClearLogo = tScrapeModifiers.MainClearLogo AndAlso Master.eSettings.TVShowClearLogoAnyEnabled
                DoMainExtrafanarts = tScrapeModifiers.MainExtrafanarts AndAlso Master.eSettings.TVShowExtrafanartsAnyEnabled
                DoMainFanart = tScrapeModifiers.MainFanart AndAlso Master.eSettings.TVShowFanartAnyEnabled
                DoMainKeyart = tScrapeModifiers.MainKeyart AndAlso Master.eSettings.TVShowKeyartAnyEnabled
                DoMainLandscape = tScrapeModifiers.MainLandscape AndAlso Master.eSettings.TVShowLandscapeAnyEnabled
                DoMainPoster = tScrapeModifiers.MainPoster AndAlso Master.eSettings.TVShowPosterAnyEnabled
                DoSeasonBanner = tScrapeModifiers.SeasonBanner AndAlso Master.eSettings.TVSeasonBannerAnyEnabled
                DoSeasonFanart = tScrapeModifiers.SeasonFanart AndAlso Master.eSettings.TVSeasonFanartAnyEnabled
                DoSeasonLandscape = tScrapeModifiers.SeasonLandscape AndAlso Master.eSettings.TVSeasonLandscapeAnyEnabled
                DoSeasonPoster = tScrapeModifiers.SeasonPoster AndAlso Master.eSettings.TVSeasonPosterAnyEnabled
                If DoMainExtrafanarts OrElse DoSeasonBanner OrElse DoSeasonFanart OrElse DoSeasonLandscape OrElse DoSeasonPoster Then noSubImages = False
            Case Enums.ContentType.TVShow
                DoMainBanner = tScrapeModifiers.MainBanner AndAlso Master.eSettings.TVShowBannerAnyEnabled
                DoMainCharacterArt = tScrapeModifiers.MainCharacterArt AndAlso Master.eSettings.TVShowCharacterArtAnyEnabled
                DoMainClearArt = tScrapeModifiers.MainClearArt AndAlso Master.eSettings.TVShowClearArtAnyEnabled
                DoMainClearLogo = tScrapeModifiers.MainClearLogo AndAlso Master.eSettings.TVShowClearLogoAnyEnabled
                DoMainExtrafanarts = tScrapeModifiers.MainExtrafanarts AndAlso Master.eSettings.TVShowExtrafanartsAnyEnabled
                DoMainFanart = tScrapeModifiers.MainFanart AndAlso Master.eSettings.TVShowFanartAnyEnabled
                DoMainKeyart = tScrapeModifiers.MainKeyart AndAlso Master.eSettings.TVShowKeyartAnyEnabled
                DoMainLandscape = tScrapeModifiers.MainLandscape AndAlso Master.eSettings.TVShowLandscapeAnyEnabled
                DoMainPoster = tScrapeModifiers.MainPoster AndAlso Master.eSettings.TVShowPosterAnyEnabled
                If DoMainExtrafanarts Then noSubImages = False
            Case Enums.ContentType.TVEpisode
                DoEpisodeFanart = tScrapeModifiers.EpisodeFanart AndAlso Master.eSettings.TVEpisodeFanartAnyEnabled
                DoEpisodePoster = tScrapeModifiers.EpisodePoster AndAlso Master.eSettings.TVEpisodePosterAnyEnabled
            Case Enums.ContentType.TVSeason
                DoAllSeasonsBanner = tScrapeModifiers.AllSeasonsBanner AndAlso Master.eSettings.TVAllSeasonsBannerAnyEnabled
                DoAllSeasonsFanart = tScrapeModifiers.AllSeasonsFanart AndAlso Master.eSettings.TVAllSeasonsFanartAnyEnabled
                DoAllSeasonsLandscape = tScrapeModifiers.AllSeasonsLandscape AndAlso Master.eSettings.TVAllSeasonsLandscapeAnyEnabled
                DoAllSeasonsPoster = tScrapeModifiers.AllSeasonsPoster AndAlso Master.eSettings.TVAllSeasonsPosterAnyEnabled
                DoSeasonBanner = tScrapeModifiers.SeasonBanner AndAlso Master.eSettings.TVSeasonBannerAnyEnabled
                DoSeasonFanart = tScrapeModifiers.SeasonFanart AndAlso Master.eSettings.TVSeasonFanartAnyEnabled
                DoSeasonLandscape = tScrapeModifiers.SeasonLandscape AndAlso Master.eSettings.TVSeasonLandscapeAnyEnabled
                DoSeasonPoster = tScrapeModifiers.SeasonPoster AndAlso Master.eSettings.TVSeasonPosterAnyEnabled
        End Select

        'If we don't have any SubImage we can hide the panel
        If noSubImages Then
            pnlImgSelectLeft.Visible = False
        End If
    End Sub

    Private Sub Setup()
        btnCancel.Text = Master.eLang.GetString(167, "Cancel")
        btnExtrafanarts.Text = Master.eLang.GetString(992, "Extrafanarts")
        btnExtrathumbs.Text = Master.eLang.GetString(153, "Extrathumbs")
        btnOK.Text = Master.eLang.GetString(179, "OK")
        btnSeasonBanner.Text = Master.eLang.GetString(1017, "Season Banner")
        btnSeasonFanart.Text = Master.eLang.GetString(686, "Season Fanart")
        btnSeasonLandscape.Text = Master.eLang.GetString(1018, "Season Landscape")
        btnSeasonPoster.Text = Master.eLang.GetString(685, "Season Poster")
    End Sub

    Private Sub SubImageTypeChanged(ByVal tModifierType As Enums.ModifierType)
        If Not currSubImageSelectedType = tModifierType Then
            currSubImageSelectedType = tModifierType
            ClearListImages()
            CreateSubImages()
            If currSubImageSelectedType = Enums.ModifierType.MainExtrafanarts OrElse currSubImageSelectedType = Enums.ModifierType.MainExtrathumbs Then
                currSubImage = New iTag With {.ImageType = currSubImageSelectedType, .iSeason = -2}
                DeselectAllTopImages()
                CreateListImages(currSubImage)
            End If
        End If
        pnlImgSelectMain.Focus()
    End Sub

    Private Sub tmrReorderMainList_Tick(sender As Object, e As EventArgs) Handles tmrReorderMainList.Tick
        tmrReorderMainList.Stop()
        If UsesProgressiveThumbnails Then
            UpdateThumbnailViewport()
        Else
            ReorderListImages()
        End If
    End Sub

#End Region 'Methods

#Region "Nested Types"

    Private Structure iTag

#Region "Fields"

        Dim Image As MediaContainers.Image
        Dim ImageType As Enums.ModifierType
        Dim iIndex As Integer
        Dim iSeason As Integer
        Dim strResolution As String
        Dim strSeason As String
        Dim strTitle As String

#End Region 'Fields

    End Structure

#End Region 'Nested Types

End Class
