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

Public Class Addon
    Implements Interfaces.ScraperModule_Data_Movie
    Implements Interfaces.ScraperModule_Data_TV
    Implements Interfaces.CancellableMovieMetadataProvider
    Implements Interfaces.MovieMetadataByConfirmedIds
    Implements Interfaces.CancellableTVMetadataProvider
    Implements Interfaces.TVShowPublicRatingsByConfirmedIds


#Region "Fields"

    Shared logger As Logger = LogManager.GetCurrentClassLogger()

    Public Shared _AssemblyName As String
    Public Shared ConfigScrapeOptions_Movie As New Structures.ScrapeOptions
    Public Shared ConfigScrapeOptions_TV As New Structures.ScrapeOptions
    Public Shared ConfigScrapeModifier_Movie As New Structures.ScrapeModifiers
    Public Shared ConfigScrapeModifier_TV As New Structures.ScrapeModifiers

    Private _Name As String = "Trakttv_Data"
    Private _ScraperEnabled_Movie As Boolean = False
    Private _ScraperEnabled_TV As Boolean = False
    Private _setup_Movie As frmSettingsHolder_Movie
    Private _setup_TV As frmSettingsHolder_TV

    Private _AddonSettings_Movie As New AddonSettings
    Private _AddonSettings_TV As New AddonSettings
    Private _TraktAPI_Movie As New clsAPITrakt
    Private _TraktAPI_TV As New clsAPITrakt

#End Region 'Fields

#Region "Events"

    'Movie part
    Public Event ModuleSettingsChanged_Movie() Implements Interfaces.ScraperModule_Data_Movie.ModuleSettingsChanged
    Public Event ScraperEvent_Movie(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object) Implements Interfaces.ScraperModule_Data_Movie.ScraperEvent
    Public Event ScraperSetupChanged_Movie(ByVal name As String, ByVal State As Boolean, ByVal difforder As Integer) Implements Interfaces.ScraperModule_Data_Movie.ScraperSetupChanged
    Public Event SetupNeedsRestart_Movie() Implements Interfaces.ScraperModule_Data_Movie.SetupNeedsRestart

    'TV part
    Public Event ModuleSettingsChanged_TV() Implements Interfaces.ScraperModule_Data_TV.ModuleSettingsChanged
    Public Event ScraperEvent_TV(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object) Implements Interfaces.ScraperModule_Data_TV.ScraperEvent
    Public Event ScraperSetupChanged_TV(ByVal name As String, ByVal State As Boolean, ByVal difforder As Integer) Implements Interfaces.ScraperModule_Data_TV.ScraperSetupChanged
    Public Event SetupNeedsRestart_TV() Implements Interfaces.ScraperModule_Data_TV.SetupNeedsRestart

#End Region 'Events

#Region "Properties"

    ReadOnly Property ModuleName() As String Implements Interfaces.ScraperModule_Data_Movie.ModuleName, Interfaces.ScraperModule_Data_TV.ModuleName
        Get
            Return _Name
        End Get
    End Property

    ReadOnly Property ModuleVersion() As String Implements Interfaces.ScraperModule_Data_Movie.ModuleVersion, Interfaces.ScraperModule_Data_TV.ModuleVersion
        Get
            Return FileVersionInfo.GetVersionInfo(Reflection.Assembly.GetExecutingAssembly.Location).FileVersion.ToString
        End Get
    End Property

    Property ScraperEnabled_Movie() As Boolean Implements Interfaces.ScraperModule_Data_Movie.ScraperEnabled
        Get
            Return _ScraperEnabled_Movie
        End Get
        Set(ByVal value As Boolean)
            _ScraperEnabled_Movie = value
            If _ScraperEnabled_Movie Then
                _TraktAPI_Movie.Configure(_AddonSettings_Movie, "0679d762ec6de44d93e0ea42a3b7662cfd8c4e9f430e82550d83a2bc8e25072b", "0581ff6f5075003dbe4620c959e1200d06cce7de639f268f7182b588ffdaa1a1")
                If If(_setup_Movie?.chkUserRating.Checked, ConfigScrapeOptions_Movie.bMainUserRating) Then _TraktAPI_Movie.OfferAuthorization()
            End If
        End Set
    End Property

    Property ScraperEnabled_TV() As Boolean Implements Interfaces.ScraperModule_Data_TV.ScraperEnabled
        Get
            Return _ScraperEnabled_TV
        End Get
        Set(ByVal value As Boolean)
            _ScraperEnabled_TV = value
            If _ScraperEnabled_TV Then
                _TraktAPI_TV.Configure(_AddonSettings_TV, "f91af6501263371353f6d1f5d9ff924934c796b555c0341044336e94080021f1", "20ec71842c1da85dadb554d7920c22b4efb0aeb198fa606880a9e36ffd7c95c4")
                If If(_setup_TV?.chkScraperShowUserRating.Checked, ConfigScrapeOptions_TV.bMainUserRating) OrElse
                    If(_setup_TV?.chkScraperEpisodeUserRating.Checked, ConfigScrapeOptions_TV.bEpisodeUserRating) Then _TraktAPI_TV.OfferAuthorization()
            End If
        End Set
    End Property

#End Region 'Properties

#Region "Methods"

    Private Sub Handle_ModuleSettingsChanged_Movie()
        RaiseEvent ModuleSettingsChanged_Movie()
    End Sub

    Private Sub Handle_ModuleSettingsChanged_TV()
        RaiseEvent ModuleSettingsChanged_TV()
    End Sub

    Private Sub Handle_NewToken_Movie()
        _AddonSettings_Movie.APIAccessToken = _TraktAPI_Movie.AccessToken
        _AddonSettings_Movie.APICreated = Functions.ConvertToUnixTimestamp(_TraktAPI_Movie.Created).ToString
        _AddonSettings_Movie.APIExpiresInSeconds = _TraktAPI_Movie.ExpiresInSeconds.ToString
        _AddonSettings_Movie.APIRefreshToken = _TraktAPI_Movie.RefreshToken
        SaveSettings_Movie()
    End Sub

    Private Sub Handle_NewToken_TV()
        _AddonSettings_TV.APIAccessToken = _TraktAPI_TV.AccessToken
        _AddonSettings_TV.APICreated = Functions.ConvertToUnixTimestamp(_TraktAPI_TV.Created).ToString
        _AddonSettings_TV.APIExpiresInSeconds = _TraktAPI_TV.ExpiresInSeconds.ToString
        _AddonSettings_TV.APIRefreshToken = _TraktAPI_TV.RefreshToken
        SaveSettings_TV()
    End Sub

    Private Sub Handle_SetupNeedsRestart_Movie()
        RaiseEvent SetupNeedsRestart_Movie()
    End Sub

    Private Sub Handle_SetupNeedsRestart_TV()
        RaiseEvent SetupNeedsRestart_TV()
    End Sub

    Private Sub Handle_SetupScraperChanged_Movie(ByVal state As Boolean, ByVal difforder As Integer)
        ScraperEnabled_Movie = state
        RaiseEvent ScraperSetupChanged_Movie(String.Concat(_Name, "_Movie"), state, difforder)
    End Sub

    Private Sub Handle_SetupScraperChanged_TV(ByVal state As Boolean, ByVal difforder As Integer)
        ScraperEnabled_TV = state
        RaiseEvent ScraperSetupChanged_TV(String.Concat(_Name, "_TV"), state, difforder)
    End Sub

    Sub Init_Movie(ByVal sAssemblyName As String) Implements Interfaces.ScraperModule_Data_Movie.Init
        _AssemblyName = sAssemblyName
        LoadSettings_Movie()
        AddHandler _TraktAPI_Movie.NewTokenCreated, AddressOf Handle_NewToken_Movie
    End Sub

    Sub Init_TV(ByVal sAssemblyName As String) Implements Interfaces.ScraperModule_Data_TV.Init
        _AssemblyName = sAssemblyName
        LoadSettings_TV()
        AddHandler _TraktAPI_TV.NewTokenCreated, AddressOf Handle_NewToken_TV
    End Sub

    Function InjectSetupScraper_Movie() As Containers.SettingsPanel Implements Interfaces.ScraperModule_Data_Movie.InjectSetupScraper
        Dim SPanel As New Containers.SettingsPanel
        _setup_Movie = New frmSettingsHolder_Movie
        LoadSettings_Movie()
        _setup_Movie.chkEnabled.Checked = _ScraperEnabled_Movie

        _setup_Movie.chkRating.Checked = ConfigScrapeOptions_Movie.bMainRating
        _setup_Movie.chkUserRating.Checked = ConfigScrapeOptions_Movie.bMainUserRating

        _setup_Movie.orderChanged()

        SPanel.Name = String.Concat(_Name, "_Movie")
        SPanel.Text = "Trakttv"
        SPanel.Prefix = "TrakttvMovieInfo_"
        SPanel.Order = 110
        SPanel.Parent = "pnlMovieData"
        SPanel.Type = Master.eLang.GetString(36, "Movies")
        SPanel.ImageIndex = If(_ScraperEnabled_Movie, 9, 10)
        SPanel.Panel = _setup_Movie.pnlSettings

        AddHandler _setup_Movie.SetupScraperChanged, AddressOf Handle_SetupScraperChanged_Movie
        AddHandler _setup_Movie.ModuleSettingsChanged, AddressOf Handle_ModuleSettingsChanged_Movie
        Return SPanel
    End Function

    Function InjectSetupScraper_TV() As Containers.SettingsPanel Implements Interfaces.ScraperModule_Data_TV.InjectSetupScraper
        Dim SPanel As New Containers.SettingsPanel
        _setup_TV = New frmSettingsHolder_TV
        LoadSettings_TV()
        _setup_TV.chkEnabled.Checked = _ScraperEnabled_TV

        _setup_TV.chkScraperShowRating.Checked = ConfigScrapeOptions_TV.bMainRating
        _setup_TV.chkScraperShowUserRating.Checked = ConfigScrapeOptions_TV.bMainUserRating
        _setup_TV.chkScraperEpisodeRating.Checked = ConfigScrapeOptions_TV.bEpisodeRating
        _setup_TV.chkScraperEpisodeUserRating.Checked = ConfigScrapeOptions_TV.bEpisodeUserRating

        _setup_TV.orderChanged()

        SPanel.Name = String.Concat(_Name, "_TV")
        SPanel.Text = "Trakttv"
        SPanel.Prefix = "TrakttvTVInfo_"
        SPanel.Order = 110
        SPanel.Parent = "pnlTVData"
        SPanel.Type = Master.eLang.GetString(653, "TV Shows")
        SPanel.ImageIndex = If(_ScraperEnabled_TV, 9, 10)
        SPanel.Panel = _setup_TV.pnlSettings

        AddHandler _setup_TV.SetupScraperChanged, AddressOf Handle_SetupScraperChanged_TV
        AddHandler _setup_TV.ModuleSettingsChanged, AddressOf Handle_ModuleSettingsChanged_TV
        Return SPanel
    End Function

    Sub LoadSettings_Movie()
        ConfigScrapeOptions_Movie.bMainRating = AdvancedSettings.GetBooleanSetting("DoRating", True)
        ConfigScrapeOptions_Movie.bMainUserRating = AdvancedSettings.GetBooleanSetting("DoUserRating", True)
        _AddonSettings_Movie.APIAccessToken = AdvancedSettings.GetSetting("APIAccessToken", String.Empty, , Enums.ContentType.Movie)
        _AddonSettings_Movie.APICreated = AdvancedSettings.GetSetting("APICreatedAt", "0", , Enums.ContentType.Movie)
        _AddonSettings_Movie.APIExpiresInSeconds = AdvancedSettings.GetSetting("APIExpiresInSeconds", "0", , Enums.ContentType.Movie)
        _AddonSettings_Movie.APIRefreshToken = AdvancedSettings.GetSetting("APIRefreshToken", String.Empty, , Enums.ContentType.Movie)
    End Sub

    Sub LoadSettings_TV()
        ConfigScrapeOptions_TV.bEpisodeRating = AdvancedSettings.GetBooleanSetting("DoRating", True, , Enums.ContentType.TVEpisode)
        ConfigScrapeOptions_TV.bEpisodeUserRating = AdvancedSettings.GetBooleanSetting("DoUserRating", True, , Enums.ContentType.TVEpisode)
        ConfigScrapeOptions_TV.bMainRating = AdvancedSettings.GetBooleanSetting("DoRating", True, , Enums.ContentType.TVShow)
        ConfigScrapeOptions_TV.bMainUserRating = AdvancedSettings.GetBooleanSetting("DoUserRating", True, , Enums.ContentType.TVShow)
        _AddonSettings_TV.APIAccessToken = AdvancedSettings.GetSetting("APIAccessToken", String.Empty, , Enums.ContentType.TV)
        _AddonSettings_TV.APICreated = AdvancedSettings.GetSetting("APICreatedAt", "0", , Enums.ContentType.TV)
        _AddonSettings_TV.APIExpiresInSeconds = AdvancedSettings.GetSetting("APIExpiresInSeconds", "0", , Enums.ContentType.TV)
        _AddonSettings_TV.APIRefreshToken = AdvancedSettings.GetSetting("APIRefreshToken", String.Empty, , Enums.ContentType.TV)
    End Sub

    Sub SaveSettings_Movie()
        Using settings = New AdvancedSettings()
            settings.SetBooleanSetting("DoRating", ConfigScrapeOptions_Movie.bMainRating, , , Enums.ContentType.Movie)
            settings.SetBooleanSetting("DoUserRating", ConfigScrapeOptions_Movie.bMainUserRating, , , Enums.ContentType.Movie)
            settings.SetSetting("APIAccessToken", _AddonSettings_Movie.APIAccessToken, , , Enums.ContentType.Movie)
            settings.SetSetting("APICreatedAt", _AddonSettings_Movie.APICreated, , , Enums.ContentType.Movie)
            settings.SetSetting("APIExpiresInSeconds", _AddonSettings_Movie.APIExpiresInSeconds, , , Enums.ContentType.Movie)
            settings.SetSetting("APIRefreshToken", _AddonSettings_Movie.APIRefreshToken, , , Enums.ContentType.Movie)
        End Using
    End Sub

    Sub SaveSettings_TV()
        Using settings = New AdvancedSettings()
            settings.SetBooleanSetting("DoRating", ConfigScrapeOptions_TV.bEpisodeRating, , , Enums.ContentType.TVEpisode)
            settings.SetBooleanSetting("DoUserRating", ConfigScrapeOptions_TV.bEpisodeUserRating, , , Enums.ContentType.TVEpisode)
            settings.SetBooleanSetting("DoRating", ConfigScrapeOptions_TV.bMainRating, , , Enums.ContentType.TVShow)
            settings.SetBooleanSetting("DoUserRating", ConfigScrapeOptions_TV.bMainUserRating, , , Enums.ContentType.TVShow)
            settings.SetSetting("APIAccessToken", _AddonSettings_TV.APIAccessToken, , , Enums.ContentType.TV)
            settings.SetSetting("APICreatedAt", _AddonSettings_TV.APICreated, , , Enums.ContentType.TV)
            settings.SetSetting("APIExpiresInSeconds", _AddonSettings_TV.APIExpiresInSeconds, , , Enums.ContentType.TV)
            settings.SetSetting("APIRefreshToken", _AddonSettings_TV.APIRefreshToken, , , Enums.ContentType.TV)
        End Using
    End Sub

    Sub SaveSetupScraper_Movie(ByVal DoDispose As Boolean) Implements Interfaces.ScraperModule_Data_Movie.SaveSetupScraper
        ConfigScrapeOptions_Movie.bMainRating = _setup_Movie.chkRating.Checked
        ConfigScrapeOptions_Movie.bMainUserRating = _setup_Movie.chkUserRating.Checked

        SaveSettings_Movie()
        If _ScraperEnabled_Movie AndAlso ConfigScrapeOptions_Movie.bMainUserRating Then _TraktAPI_Movie.OfferAuthorization()
        If DoDispose Then
            RemoveHandler _setup_Movie.SetupScraperChanged, AddressOf Handle_SetupScraperChanged_Movie
            RemoveHandler _setup_Movie.ModuleSettingsChanged, AddressOf Handle_ModuleSettingsChanged_Movie
            _setup_Movie.Dispose()
            _setup_Movie = Nothing
        End If
    End Sub

    Sub SaveSetupScraper_TV(ByVal DoDispose As Boolean) Implements Interfaces.ScraperModule_Data_TV.SaveSetupScraper
        ConfigScrapeOptions_TV.bEpisodeRating = _setup_TV.chkScraperEpisodeRating.Checked
        ConfigScrapeOptions_TV.bEpisodeUserRating = _setup_TV.chkScraperEpisodeUserRating.Checked
        ConfigScrapeOptions_TV.bMainRating = _setup_TV.chkScraperShowRating.Checked
        ConfigScrapeOptions_TV.bMainUserRating = _setup_TV.chkScraperShowUserRating.Checked

        SaveSettings_TV()
        If _ScraperEnabled_TV AndAlso (ConfigScrapeOptions_TV.bMainUserRating OrElse ConfigScrapeOptions_TV.bEpisodeUserRating) Then _TraktAPI_TV.OfferAuthorization()
        If DoDispose Then
            RemoveHandler _setup_TV.SetupScraperChanged, AddressOf Handle_SetupScraperChanged_TV
            RemoveHandler _setup_TV.ModuleSettingsChanged, AddressOf Handle_ModuleSettingsChanged_TV
            _setup_TV.Dispose()
            _setup_TV = Nothing
        End If
    End Sub
    ''' <summary>
    '''  Scrape MovieDetails from Trakttv
    ''' </summary>
    ''' <param name="oDBMovie">Movie to be scraped. oDBMovie as ByRef to use existing data for identifing movie and to fill with IMDB/TMDB ID for next scraper</param>
    ''' <param name="nMovie">New scraped movie data</param>
    ''' <param name="Options">What kind of data is being requested from the scrape(global scraper settings)</param>
    ''' <returns>Database.DBElement Object (nMovie) which contains the scraped data</returns>
    ''' <remarks></remarks>
    Function Scraper_Movie(ByRef oDBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers,
                           ByRef ScrapeType As Enums.ScrapeType, ByRef ScrapeOptions As Structures.ScrapeOptions) As Interfaces.ModuleResult_Data_Movie Implements Interfaces.ScraperModule_Data_Movie.Scraper_Movie
        Return ScrapeMovie(oDBElement, ScrapeModifiers, ScrapeType, ScrapeOptions, Nothing)
    End Function

    Public Function ScrapeMovie(ByRef item As Database.DBElement, ByRef modifiers As Structures.ScrapeModifiers,
                                ByRef scrapeType As Enums.ScrapeType, ByRef options As Structures.ScrapeOptions,
                                cancellationPending As Func(Of Boolean)) As Interfaces.ModuleResult_Data_Movie Implements Interfaces.CancellableMovieMetadataProvider.ScrapeMovie
        Dim filtered = Functions.ScrapeOptionsAndAlso(options, ConfigScrapeOptions_Movie)
        If Not modifiers.MainNFO OrElse Not (filtered.bMainRating OrElse filtered.bMainUserRating) Then Return New Interfaces.ModuleResult_Data_Movie
        Dim candidate = item
        Dim result = RunMetadata("movie", Function(token) _TraktAPI_Movie.GetMovie(candidate, filtered, token), cancellationPending)
        Return New Interfaces.ModuleResult_Data_Movie With {.Result = result.Value, .Cancelled = result.Cancelled, .RetrievalFailed = result.Failed}
    End Function

    Private Function PrepareMovieFetch(imdbId As String, tmdbId As Integer, options As Structures.ScrapeOptions,
                                       cancellationPending As Func(Of Boolean)) As Func(Of Interfaces.ModuleResult_Data_Movie) Implements Interfaces.MovieMetadataByConfirmedIds.PrepareMovieFetch
        Dim filtered = Functions.ScrapeOptionsAndAlso(options, ConfigScrapeOptions_Movie)
        ' Personal ratings may refresh authorization and update provider settings.
        If Not filtered.bMainRating OrElse filtered.bMainUserRating Then Return Nothing
        Dim ids As New MediaContainers.UniqueidContainer(Enums.ContentType.Movie) With {.IMDbId = imdbId, .TMDbId = tmdbId}
        Dim scraper = _TraktAPI_Movie
        Return Function()
                   Dim result = RunMetadata("movie", Function(token) scraper.GetMovieByIds(ids, filtered, token), cancellationPending)
                   Return New Interfaces.ModuleResult_Data_Movie With {.Result = result.Value, .Cancelled = result.Cancelled, .RetrievalFailed = result.Failed}
               End Function
    End Function

    Function Scraper_TV(ByRef oDBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers,
                        ByRef ScrapeType As Enums.ScrapeType, ByRef ScrapeOptions As Structures.ScrapeOptions) As Interfaces.ModuleResult_Data_TVShow Implements Interfaces.ScraperModule_Data_TV.Scraper_TVShow
        Return ScrapeTVShow(oDBElement, ScrapeModifiers, ScrapeType, ScrapeOptions, Nothing)
    End Function

    Public Function ScrapeTVShow(ByRef item As Database.DBElement, ByRef modifiers As Structures.ScrapeModifiers,
                                 ByRef scrapeType As Enums.ScrapeType, ByRef options As Structures.ScrapeOptions,
                                 cancellationPending As Func(Of Boolean)) As Interfaces.ModuleResult_Data_TVShow Implements Interfaces.CancellableTVMetadataProvider.ScrapeTVShow
        If modifiers.DoSearch Then Return New Interfaces.ModuleResult_Data_TVShow
        Dim filtered = Functions.ScrapeOptionsAndAlso(options, ConfigScrapeOptions_TV)
        filtered.bMainRating = filtered.bMainRating AndAlso modifiers.MainNFO
        filtered.bMainUserRating = filtered.bMainUserRating AndAlso modifiers.MainNFO
        Dim localEpisodes = Array.Empty(Of Database.DBElement)()
        If modifiers.withEpisodes AndAlso modifiers.EpisodeNFO AndAlso item.Ordering <> Enums.EpisodeOrdering.DayOfYear AndAlso
            (filtered.bEpisodeRating OrElse filtered.bEpisodeUserRating) Then
            ' A full show load includes metadata-only entries for missing episodes.
            localEpisodes = item.Episodes.Where(Function(episode) episode.FilenameSpecified AndAlso episode.TVEpisode IsNot Nothing).ToArray()
        End If
        If Not (filtered.bMainRating OrElse filtered.bMainUserRating OrElse localEpisodes.Length > 0) Then Return New Interfaces.ModuleResult_Data_TVShow
        Dim candidate = item
        Dim result = RunMetadata("show", Function(token) _TraktAPI_TV.GetShow(candidate, filtered, localEpisodes, token), cancellationPending)
        Return New Interfaces.ModuleResult_Data_TVShow With {.Result = result.Value, .Cancelled = result.Cancelled, .RetrievalFailed = result.Failed}
    End Function

    Private Function PrepareTVShowRatingsFetch(ids As MediaContainers.UniqueidContainer, options As Structures.ScrapeOptions,
                                               cancellationPending As Func(Of Boolean)) As Func(Of Interfaces.ModuleResult_Data_TVShow) Implements Interfaces.TVShowPublicRatingsByConfirmedIds.PrepareTVShowRatingsFetch
        Dim filtered = Functions.ScrapeOptionsAndAlso(options, ConfigScrapeOptions_TV)
        If Not filtered.bMainRating OrElse filtered.bMainUserRating Then Return Nothing
        Dim scraper = _TraktAPI_TV
        Dim confirmedIds As New MediaContainers.UniqueidContainer(Enums.ContentType.TVShow) With {
            .IMDbId = ids.IMDbId, .TVDbId = ids.TVDbId, .TMDbId = ids.TMDbId
        }
        Return Function()
                   Dim result = RunMetadata("show", Function(token) scraper.GetShowPublicRatings(confirmedIds, token), cancellationPending)
                   Return New Interfaces.ModuleResult_Data_TVShow With {.Result = result.Value, .Cancelled = result.Cancelled, .RetrievalFailed = result.Failed}
               End Function
    End Function

    Public Function Scraper_TVEpisode(ByRef oDBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions) As Interfaces.ModuleResult_Data_TVEpisode Implements Interfaces.ScraperModule_Data_TV.Scraper_TVEpisode
        Return ScrapeTVEpisode(oDBElement, ScrapeOptions, Nothing)
    End Function

    Public Function ScrapeTVEpisode(ByRef item As Database.DBElement, options As Structures.ScrapeOptions,
                                    cancellationPending As Func(Of Boolean)) As Interfaces.ModuleResult_Data_TVEpisode Implements Interfaces.CancellableTVMetadataProvider.ScrapeTVEpisode
        Dim filtered = Functions.ScrapeOptionsAndAlso(options, ConfigScrapeOptions_TV)
        If Not (filtered.bEpisodeRating OrElse filtered.bEpisodeUserRating) Then Return New Interfaces.ModuleResult_Data_TVEpisode
        Dim candidate = item
        Dim result = RunMetadata("episode", Function(token) _TraktAPI_TV.GetEpisode(candidate, filtered, token), cancellationPending)
        Return New Interfaces.ModuleResult_Data_TVEpisode With {.Result = result.Value, .Cancelled = result.Cancelled, .RetrievalFailed = result.Failed}
    End Function

    Public Function Scraper_TVSeason(ByRef oDBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions) As Interfaces.ModuleResult_Data_TVSeason Implements Interfaces.ScraperModule_Data_TV.Scraper_TVSeason
        Return ScrapeTVSeason(oDBElement, ScrapeOptions, Nothing)
    End Function

    Public Function ScrapeTVSeason(ByRef item As Database.DBElement, options As Structures.ScrapeOptions,
                                   cancellationPending As Func(Of Boolean)) As Interfaces.ModuleResult_Data_TVSeason Implements Interfaces.CancellableTVMetadataProvider.ScrapeTVSeason
        Return New Interfaces.ModuleResult_Data_TVSeason
    End Function

    Private Shared Function RunMetadata(Of T)(operation As String, retrieve As Func(Of CancellationToken, Task(Of T)),
                                              cancellationPending As Func(Of Boolean)) As (Value As T, Cancelled As Boolean, Failed As Boolean)
        If If(cancellationPending?.Invoke(), False) Then Return (Nothing, True, False)
        Using cancellation As New CancellationTokenSource()
            Try
                Dim pending = Task.Run(Function() retrieve(cancellation.Token))
                While Task.WaitAny({pending}, 50) = -1
                    If If(cancellationPending?.Invoke(), False) Then cancellation.Cancel()
                End While
                If cancellation.IsCancellationRequested OrElse If(cancellationPending?.Invoke(), False) Then Return (Nothing, True, False)
                Return (pending.GetAwaiter().GetResult(), False, False)
            Catch ex As Exception
                If cancellation.IsCancellationRequested OrElse If(cancellationPending?.Invoke(), False) Then Return (Nothing, True, False)
                clsAPITrakt.LogFailure(operation, ex)
                Return (Nothing, False, True)
            End Try
        End Using
    End Function

    Function GetMovieStudio(ByRef DBMovie As Database.DBElement, ByRef studio As List(Of String)) As Interfaces.ModuleResult Implements Interfaces.ScraperModule_Data_Movie.GetMovieStudio
        If (DBMovie.Movie Is Nothing OrElse String.IsNullOrEmpty(DBMovie.Movie.UniqueIDs.IMDbId)) Then
            logger.Error("Attempting to get studio for undefined movie")
            Return New Interfaces.ModuleResult
        End If

        LoadSettings_Movie()
        Return New Interfaces.ModuleResult With {.breakChain = False}
    End Function

    Function GetTMDbIdByIMDbId(ByVal imdbId As String, ByRef tmdbId As Integer) As Interfaces.ModuleResult Implements Interfaces.ScraperModule_Data_Movie.GetTMDbIdByIMDbId
        Return New Interfaces.ModuleResult With {.breakChain = False}
    End Function

    Public Sub ScraperOrderChanged_Movie() Implements Interfaces.ScraperModule_Data_Movie.ScraperOrderChanged
        _setup_Movie.orderChanged()
    End Sub

    Public Sub ScraperOrderChanged_TV() Implements Interfaces.ScraperModule_Data_TV.ScraperOrderChanged
        _setup_TV.orderChanged()
    End Sub

#End Region 'Methods

#Region "Nested Types"

    Structure AddonSettings

#Region "Fields"

        Dim APIAccessToken As String
        Dim APICreated As String
        Dim APIExpiresInSeconds As String
        Dim APIRefreshToken As String

#End Region 'Fields

    End Structure

#End Region 'Nested Types

End Class
