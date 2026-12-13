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
Imports System.Diagnostics
Imports System.Globalization
Imports System.Threading
Imports TMDbLib.Client
Imports TMDbLib.Objects.Find
Imports TMDbLib.Objects.General
Imports TMDbLib.Objects.TvShows

Public Class clsAPITMDB

#Region "Fields"

    Shared logger As Logger = LogManager.GetCurrentClassLogger()

    Private _client As TMDbLib.Client.TMDbClient
    Private Const MaxCachedCatalogs As Integer = 128
    Private ReadOnly _catalogLifetime As TimeSpan
    Private ReadOnly _catalogs As New Dictionary(Of (Client As TMDbClient, Language As String, Operation As String, Id As Integer,
                                                      Season As Integer, Episode As Integer, Methods As Integer),
                                                    (Expires As DateTime, Catalog As Object))

#End Region 'Fields

#Region "Methods"

    Private ReadOnly _createClient As Func(Of String, TMDbClient)
    Private ReadOnly _requestTimeout As TimeSpan
    Private ReadOnly _seasonBudget As TimeSpan
    Private ReadOnly _initializationLock As New Object
    Private _initialization As Task(Of TMDbClient)
    Private _initializationKey As String
    Private _retryAfterUtc As DateTime

    Public Sub New()
        Me.New(Function(key) New TMDbClient(key, serializer:=New TvFindSerializer()),
               TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(30), TimeSpan.FromMinutes(5))
    End Sub

    Friend Sub New(createClient As Func(Of String, TMDbClient), requestTimeout As TimeSpan, seasonBudget As TimeSpan)
        Me.New(createClient, requestTimeout, seasonBudget, TimeSpan.Zero)
    End Sub

    Friend Sub New(createClient As Func(Of String, TMDbClient), requestTimeout As TimeSpan, seasonBudget As TimeSpan,
                   catalogLifetime As TimeSpan)
        _createClient = createClient
        _requestTimeout = requestTimeout
        _seasonBudget = seasonBudget
        _catalogLifetime = catalogLifetime
    End Sub

    Public Function CreateAPI(specialSettings As TMDB_Image.AddonSettings) As Task
        Return EnsureAPIAsync(specialSettings.APIKey, retryFailed:=True)
    End Function

    Friend Function EnsureAPI(specialSettings As TMDB_Image.AddonSettings, cancellationPending As Func(Of Boolean)) As Boolean
        ThrowIfCancelled(cancellationPending)
        Dim pending = EnsureAPIAsync(specialSettings.APIKey, retryFailed:=False)
        While Task.WaitAny({pending}, 50) = -1
            ThrowIfCancelled(cancellationPending)
        End While
        ThrowIfCancelled(cancellationPending)
        Return pending.GetAwaiter().GetResult()
    End Function

    Private Async Function EnsureAPIAsync(key As String, retryFailed As Boolean) As Task(Of Boolean)
        Dim pending As Task(Of TMDbClient)
        SyncLock _initializationLock
            If _initialization Is Nothing OrElse Not String.Equals(_initializationKey, key, StringComparison.Ordinal) OrElse
                (_initialization.Status = TaskStatus.RanToCompletion AndAlso _initialization.Result Is Nothing AndAlso
                 (retryFailed OrElse DateTime.UtcNow >= _retryAfterUtc)) Then
                _initializationKey = key
                _retryAfterUtc = DateTime.MaxValue
                _initialization = Task.Run(Function() InitializeClient(key))
            End If
            pending = _initialization
        End SyncLock

        Dim client = Await pending.ConfigureAwait(False)
        SyncLock _initializationLock
            If pending IsNot _initialization Then Return False
            If client Is Nothing AndAlso _retryAfterUtc = DateTime.MaxValue Then
                _retryAfterUtc = DateTime.UtcNow.AddMinutes(1)
            End If
            _client = client
            Return client IsNot Nothing
        End SyncLock
    End Function

    Private Async Function InitializeClient(key As String) As Task(Of TMDbClient)
        If String.IsNullOrWhiteSpace(key) Then
            logger.Warn("[TMDB_Image] No API key available")
            Return Nothing
        End If

        Try
            Dim client = _createClient(key)
            Dim response As TMDbLib.Objects.Configuration.APIConfiguration
            Using deadline As New CancellationTokenSource(_requestTimeout)
                response = Await client.GetAPIConfiguration(deadline.Token).ConfigureAwait(False)
            End Using
            Dim images = response?.Images
            If String.IsNullOrEmpty(images?.BaseUrl) Then
                logger.Warn("[TMDB_Image] No usable TMDb image configuration returned")
                Return Nothing
            End If
            client.SetConfig(New TMDbConfig With {
                .ChangeKeys = response.ChangeKeys,
                .Images = New ConfigImageTypes With {
                    .BaseUrl = images.BaseUrl, .SecureBaseUrl = images.SecureBaseUrl, .BackdropSizes = images.BackdropSizes,
                    .LogoSizes = images.LogoSizes, .PosterSizes = images.PosterSizes, .ProfileSizes = images.ProfileSizes,
                    .StillSizes = images.StillSizes
                }
            })
            client.MaxRetryCount = 2
            logger.Trace("[TMDB_Image] [CreateAPI] Client created")
            Return client
        Catch ex As Exception
            logger.Warn("[TMDB_Image] Configuration retrieval failed: {0}", ex.GetBaseException().GetType().Name)
            Return Nothing
        End Try
    End Function

    Friend Shared Sub ThrowIfCancelled(cancellationPending As Func(Of Boolean))
        If If(cancellationPending?.Invoke(), False) Then Throw New OperationCanceledException()
    End Sub

    Private Function ResolveRequest(Of T As Class)(request As Func(Of CancellationToken, Task(Of T)), operation As String,
                                                   cancellationPending As Func(Of Boolean),
                                                   Optional traversalToken As CancellationToken = Nothing) As T
        ThrowIfCancelled(cancellationPending)
        Dim elapsed = Stopwatch.StartNew()
        Dim completed As Boolean
        Using deadline = CancellationTokenSource.CreateLinkedTokenSource(traversalToken, CancellationToken.None)
            deadline.CancelAfter(_requestTimeout)
            Try
                If deadline.IsCancellationRequested Then Return Nothing
                Dim token = deadline.Token
                Dim pending = Task.Run(Function() request(token), token)
                While Task.WaitAny({pending}, 50, token) = -1
                    If If(cancellationPending?.Invoke(), False) Then deadline.Cancel()
                End While
                ThrowIfCancelled(cancellationPending)
                token.ThrowIfCancellationRequested()
                Dim result = pending.GetAwaiter().GetResult()
                completed = True
                Return result
            Catch ex As Exception
                ThrowIfCancelled(cancellationPending)
                Dim reason = If(traversalToken.IsCancellationRequested, "season traversal budget exceeded",
                                If(deadline.IsCancellationRequested, "request deadline exceeded", ex.GetBaseException().GetType().Name))
                logger.Warn("[TMDB_Image] {0} failed: {1}", operation, reason)
                Return Nothing
            Finally
                logger.Trace("[TMDB_Image] Artwork request operation={0}; completed={1}; elapsedMs={2}",
                             operation, completed, elapsed.ElapsedMilliseconds)
            End Try
        End Using
    End Function

    Private Function ReadCatalog(Of T As Class)(client As TMDbClient, operation As String, id As Integer,
                                                request As Func(Of CancellationToken, Task(Of T)), hasArtwork As Func(Of T, Boolean),
                                                cancellationPending As Func(Of Boolean), Optional traversalToken As CancellationToken = Nothing,
                                                Optional seasonNumber As Integer = -1, Optional episodeNumber As Integer = -1,
                                                Optional methods As Integer = 0) As T
        If _catalogLifetime = TimeSpan.Zero Then Return ResolveRequest(request, operation, cancellationPending, traversalToken)

        ThrowIfCancelled(cancellationPending)
        If traversalToken.IsCancellationRequested Then Return Nothing
        ' A client instance belongs to one configured credential and endpoint.
        Dim key = (client, client.DefaultLanguage, operation, id, seasonNumber, episodeNumber, methods)
        SyncLock _catalogs
            Dim cached As (Expires As DateTime, Catalog As Object) = Nothing
            If _catalogs.TryGetValue(key, cached) Then
                If cached.Expires > DateTime.UtcNow Then
                    logger.Trace("[TMDB_Image] Artwork catalog cache hit: {0}", operation)
                    Return DirectCast(cached.Catalog, T)
                End If
                _catalogs.Remove(key)
            End If
        End SyncLock

        Dim result = ResolveRequest(request, operation, cancellationPending, traversalToken)
        ThrowIfCancelled(cancellationPending)
        If result IsNot Nothing AndAlso Not traversalToken.IsCancellationRequested AndAlso hasArtwork(result) Then
            SyncLock _catalogs
                If _catalogs.Count >= MaxCachedCatalogs AndAlso Not _catalogs.ContainsKey(key) Then
                    _catalogs.Remove(_catalogs.OrderBy(Function(entry) entry.Value.Expires).First().Key)
                End If
                _catalogs(key) = (DateTime.UtcNow.Add(_catalogLifetime), result)
            End SyncLock
        End If
        Return result
    End Function

    Private Shared Function HasImageCatalog(catalog As TMDbLib.Objects.General.Images) As Boolean
        Return If(catalog?.Posters?.Count, 0) > 0 OrElse If(catalog?.Backdrops?.Count, 0) > 0
    End Function

    Public Function GetImages_Movie_MovieSet(tmdbId As Integer, filteredModifiers As Structures.ScrapeModifiers, contentType As Enums.ContentType,
                                             Optional cancellationPending As Func(Of Boolean) = Nothing) As MediaContainers.SearchResultsContainer
        Dim alImagesContainer As New MediaContainers.SearchResultsContainer
        Dim client = _client

        Try
            Dim Results As TMDbLib.Objects.General.Images = Nothing
            If contentType = Enums.ContentType.Movie Then
                Results = ReadCatalog(client, "Get movie images", tmdbId,
                                      Function(token) client.GetMovieImagesAsync(tmdbId, cancellationToken:=token),
                                      Function(catalog) HasImageCatalog(catalog), cancellationPending)
            ElseIf contentType = Enums.ContentType.MovieSet Then
                Results = ReadCatalog(client, "Get collection images", tmdbId,
                                      Function(token) client.GetCollectionImagesAsync(tmdbId, cancellationToken:=token),
                                      Function(catalog) HasImageCatalog(catalog), cancellationPending)
            End If

            If Results Is Nothing Then
                Return alImagesContainer
            End If

            'MainFanart
            If (filteredModifiers.MainExtrafanarts OrElse filteredModifiers.MainExtrathumbs OrElse filteredModifiers.MainFanart) AndAlso Results.Backdrops IsNot Nothing Then
                For Each tImage In Results.Backdrops
                    Dim newImage As New MediaContainers.Image With {
                        .Height = tImage.Height.ToString,
                        .Likes = 0,
                        .LongLang = If(String.IsNullOrEmpty(tImage.Iso_639_1), String.Empty, Localization.Languages.Get_Name_By_Alpha2(tImage.Iso_639_1)),
                        .Scraper = "TMDB",
                        .ShortLang = If(String.IsNullOrEmpty(tImage.Iso_639_1), String.Empty, tImage.Iso_639_1),
                        .URLOriginal = client.Config.Images.BaseUrl & "original" & tImage.FilePath,
                        .URLThumb = client.Config.Images.BaseUrl & "w300" & tImage.FilePath,
                        .VoteAverage = tImage.VoteAverage.ToString,
                        .VoteCount = tImage.VoteCount,
                        .Width = tImage.Width.ToString
                    }
                    alImagesContainer.MainFanarts.Add(newImage)
                Next
            End If

            'MainPoster / MainKeyart
            If (filteredModifiers.MainPoster OrElse filteredModifiers.MainKeyart) AndAlso Results.Posters IsNot Nothing Then
                For Each tImage In Results.Posters
                    Dim newImage As New MediaContainers.Image With {
                        .Height = tImage.Height.ToString,
                        .Likes = 0,
                        .LongLang = If(String.IsNullOrEmpty(tImage.Iso_639_1), String.Empty, Localization.Languages.Get_Name_By_Alpha2(tImage.Iso_639_1)),
                        .Scraper = "TMDB",
                        .ShortLang = If(String.IsNullOrEmpty(tImage.Iso_639_1), String.Empty, tImage.Iso_639_1),
                        .URLOriginal = client.Config.Images.BaseUrl & "original" & tImage.FilePath,
                        .URLThumb = client.Config.Images.BaseUrl & "w185" & tImage.FilePath,
                        .VoteAverage = tImage.VoteAverage.ToString,
                        .VoteCount = tImage.VoteCount,
                        .Width = tImage.Width.ToString
                    }
                    alImagesContainer.MainPosters.Add(newImage)
                Next
            End If

        Catch ex As Exception When Not TypeOf ex Is OperationCanceledException
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try

        Return alImagesContainer
    End Function

    Public Function GetImages_TVShow(ByVal tmdbID As Integer, ByVal FilteredModifiers As Structures.ScrapeModifiers) As MediaContainers.SearchResultsContainer
        Return GetImages_TVShow(tmdbID, FilteredModifiers, Nothing)
    End Function

    Friend Function GetImages_TVShow(ByVal tmdbID As Integer, ByVal FilteredModifiers As Structures.ScrapeModifiers,
                                    ByVal identity As MediaContainers.UniqueidContainer,
                                    Optional cancellationPending As Func(Of Boolean) = Nothing,
                                    Optional standaloneSeason As Integer? = Nothing) As MediaContainers.SearchResultsContainer
        Dim alImagesContainer As New MediaContainers.SearchResultsContainer
        Dim client = _client

        Try
            If String.IsNullOrEmpty(client?.Config?.Images?.BaseUrl) Then
                logger.Warn("[TMDB_Image] [GetImages_TVShow] [Abort] TMDB client image configuration is not initialized")
                Return alImagesContainer
            End If

            Dim includeShowImages = FilteredModifiers.MainFanart OrElse FilteredModifiers.MainPoster OrElse FilteredModifiers.MainKeyart
            Dim includeSeasonArtwork = FilteredModifiers.SeasonPoster OrElse FilteredModifiers.EpisodePoster
            If standaloneSeason.HasValue Then
                ' All Seasons uses the show artwork fallback. TMDb season zero is Specials.
                If standaloneSeason.Value >= 0 AndAlso includeSeasonArtwork Then
                    AddSeasonArtwork(client, tmdbID, standaloneSeason.Value, FilteredModifiers, alImagesContainer, cancellationPending)
                End If
                If Not includeShowImages Then Return alImagesContainer
            End If

            Dim methods = If(includeShowImages, TvShowMethods.Images, TvShowMethods.Undefined)
            Dim Result = ReadCatalog(client, "Get show images and resolve TV ID", tmdbID,
                                     Function(token) TvShowLookup.GetAsync(client, tmdbID, methods, identity, token),
                                     Function(show) show.Id = tmdbID AndAlso If(includeShowImages, HasImageCatalog(show.Images), If(show.Seasons?.Count, 0) > 0),
                                     cancellationPending, methods:=CInt(methods))
            If Result Is Nothing Then
                logger.Warn(String.Format("[TMDB_Image] [GetImages_TVShow] [Abort] No result for TMDB ID {0}", tmdbID))
                Return alImagesContainer
            End If

            If identity IsNot Nothing AndAlso Result.Id <> tmdbID Then
                logger.Info("[TMDB_Image] Resolved missing TV ID {0} to {1} using external IDs.", tmdbID, Result.Id)
                tmdbID = Result.Id
                identity.TMDbId = tmdbID
            End If

            'MainFanart
            If FilteredModifiers.MainFanart AndAlso Result.Images IsNot Nothing AndAlso Result.Images.Backdrops IsNot Nothing Then
                For Each tImage In Result.Images.Backdrops
                    If tImage Is Nothing Then Continue For
                    Dim newImage As New MediaContainers.Image With {
                        .Height = tImage.Height.ToString,
                        .Likes = 0,
                        .LongLang = If(String.IsNullOrEmpty(tImage.Iso_639_1), String.Empty, Localization.Languages.Get_Name_By_Alpha2(tImage.Iso_639_1)),
                        .Scraper = "TMDB",
                        .ShortLang = If(String.IsNullOrEmpty(tImage.Iso_639_1), String.Empty, tImage.Iso_639_1),
                        .URLOriginal = client.Config.Images.BaseUrl & "original" & tImage.FilePath,
                        .URLThumb = client.Config.Images.BaseUrl & "w300" & tImage.FilePath,
                        .VoteAverage = tImage.VoteAverage.ToString,
                        .VoteCount = tImage.VoteCount,
                        .Width = tImage.Width.ToString
                    }
                    alImagesContainer.MainFanarts.Add(newImage)
                Next
            End If

            'MainPoster / MainKeyart
            If (FilteredModifiers.MainPoster OrElse FilteredModifiers.MainKeyart) AndAlso Result.Images IsNot Nothing AndAlso Result.Images.Posters IsNot Nothing Then
                For Each tImage In Result.Images.Posters
                    If tImage Is Nothing Then Continue For
                    Dim newImage As New MediaContainers.Image With {
                        .Height = tImage.Height.ToString,
                        .Likes = 0,
                        .LongLang = If(String.IsNullOrEmpty(tImage.Iso_639_1), String.Empty, Localization.Languages.Get_Name_By_Alpha2(tImage.Iso_639_1)),
                        .Scraper = "TMDB",
                        .ShortLang = If(String.IsNullOrEmpty(tImage.Iso_639_1), String.Empty, tImage.Iso_639_1),
                        .URLOriginal = client.Config.Images.BaseUrl & "original" & tImage.FilePath,
                        .URLThumb = client.Config.Images.BaseUrl & "w185" & tImage.FilePath,
                        .VoteAverage = tImage.VoteAverage.ToString,
                        .VoteCount = tImage.VoteCount,
                        .Width = tImage.Width.ToString
                    }
                    alImagesContainer.MainPosters.Add(newImage)
                Next
            End If

            'SeasonPoster
            If Not standaloneSeason.HasValue AndAlso includeSeasonArtwork AndAlso Result.Seasons IsNot Nothing Then
                Using traversal As New CancellationTokenSource(_seasonBudget)
                    For Each tSeason In Result.Seasons
                        ThrowIfCancelled(cancellationPending)
                        If traversal.IsCancellationRequested Then Exit For
                        If tSeason Is Nothing Then Continue For
                        AddSeasonArtwork(client, tmdbID, tSeason.SeasonNumber, FilteredModifiers, alImagesContainer, cancellationPending, traversal.Token)
                    Next
                    If traversal.IsCancellationRequested Then logger.Warn("[TMDB_Image] Season artwork budget exceeded for TMDb ID {0}", tmdbID)
                End Using
            End If

        Catch ex As Exception When Not TypeOf ex Is OperationCanceledException
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try

        Return alImagesContainer
    End Function

    Private Sub AddSeasonArtwork(client As TMDbClient, tmdbId As Integer, seasonNumber As Integer, modifiers As Structures.ScrapeModifiers,
                                 images As MediaContainers.SearchResultsContainer, cancellationPending As Func(Of Boolean),
                                 Optional traversalToken As CancellationToken = Nothing)
        Dim methods = If(modifiers.SeasonPoster, TvSeasonMethods.Images, TvSeasonMethods.Undefined)
        Dim season = ReadCatalog(client, "Get season artwork", tmdbId,
                                 Function(token) client.GetTvSeasonAsync(tmdbId, seasonNumber, methods, cancellationToken:=token),
                                 Function(catalog) If(modifiers.SeasonPoster, If(catalog.Images?.Posters?.Count, 0) > 0,
                                                     If(catalog.Episodes?.Any(Function(episode) Not String.IsNullOrEmpty(episode?.StillPath)), False)),
                                 cancellationPending, traversalToken, seasonNumber:=seasonNumber, methods:=CInt(methods))
        If season Is Nothing Then
            logger.Warn("[TMDB_Image] No result for TMDB ID {0}, season {1}", tmdbId, seasonNumber)
            Return
        End If

        If modifiers.SeasonPoster AndAlso season.Images?.Posters IsNot Nothing Then
            For Each image In season.Images.Posters
                If image Is Nothing Then Continue For
                images.SeasonPosters.Add(New MediaContainers.Image With {
                    .Height = image.Height.ToString,
                    .Likes = 0,
                    .LongLang = If(String.IsNullOrEmpty(image.Iso_639_1), String.Empty, Localization.Languages.Get_Name_By_Alpha2(image.Iso_639_1)),
                    .Scraper = "TMDB",
                    .Season = seasonNumber,
                    .ShortLang = If(String.IsNullOrEmpty(image.Iso_639_1), String.Empty, image.Iso_639_1),
                    .URLOriginal = client.Config.Images.BaseUrl & "original" & image.FilePath,
                    .URLThumb = client.Config.Images.BaseUrl & "w185" & image.FilePath,
                    .VoteAverage = image.VoteAverage.ToString,
                    .VoteCount = image.VoteCount,
                    .Width = image.Width.ToString
                })
            Next
        End If

        If modifiers.EpisodePoster AndAlso season.Episodes IsNot Nothing Then
            For Each episode In season.Episodes
                If episode?.StillPath Is Nothing Then Continue For
                images.EpisodePosters.Add(New MediaContainers.Image With {
                    .Episode = episode.EpisodeNumber,
                    .Scraper = "TMDB",
                    .Season = episode.SeasonNumber,
                    .URLOriginal = client.Config.Images.BaseUrl & "original" & episode.StillPath,
                    .URLThumb = client.Config.Images.BaseUrl & "w185" & episode.StillPath
                })
            Next
        End If
    End Sub

    Public Function GetImages_TVEpisode(tmdbID As Integer, iSeason As Integer, iEpisode As Integer, FilteredModifiers As Structures.ScrapeModifiers,
                                         Optional cancellationPending As Func(Of Boolean) = Nothing) As MediaContainers.SearchResultsContainer
        Dim alImagesContainer As New MediaContainers.SearchResultsContainer
        If Not FilteredModifiers.EpisodePoster Then Return alImagesContainer
        Dim client = _client

        Try
            If String.IsNullOrEmpty(client?.Config?.Images?.BaseUrl) Then
                logger.Warn("[TMDB_Image] [GetImages_TVEpisode] [Abort] TMDB client image configuration is not initialized")
                Return alImagesContainer
            End If

            Dim Results = ReadCatalog(client, "Get episode stills", tmdbID,
                                      Function(token) client.GetTvEpisodeImagesAsync(tmdbID, iSeason, iEpisode, cancellationToken:=token),
                                      Function(catalog) If(catalog.Stills?.Count, 0) > 0, cancellationPending,
                                      seasonNumber:=iSeason, episodeNumber:=iEpisode)

            If Results Is Nothing Then
                logger.Warn(String.Format("[TMDB_Image] [GetImages_TVEpisode] [Abort] No result for TMDB ID {0}, S{1}E{2}", tmdbID, iSeason, iEpisode))
                Return alImagesContainer
            End If

            'EpisodePoster
            If Results.Stills IsNot Nothing Then
                For Each tImage In Results.Stills
                    If tImage Is Nothing Then Continue For
                    Dim newImage As New MediaContainers.Image With {
                        .Episode = iEpisode,
                        .Height = tImage.Height.ToString,
                        .Likes = 0,
                        .LongLang = If(String.IsNullOrEmpty(tImage.Iso_639_1), String.Empty, Localization.Languages.Get_Name_By_Alpha2(tImage.Iso_639_1)),
                        .Scraper = "TMDB",
                        .Season = iSeason,
                        .ShortLang = If(String.IsNullOrEmpty(tImage.Iso_639_1), String.Empty, tImage.Iso_639_1),
                        .URLOriginal = client.Config.Images.BaseUrl & "original" & tImage.FilePath,
                        .URLThumb = client.Config.Images.BaseUrl & "w185" & tImage.FilePath,
                        .VoteAverage = tImage.VoteAverage.ToString,
                        .VoteCount = tImage.VoteCount,
                        .Width = tImage.Width.ToString
                    }
                    alImagesContainer.EpisodePosters.Add(newImage)
                Next
            End If

        Catch ex As Exception When Not TypeOf ex Is OperationCanceledException
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try

        Return alImagesContainer
    End Function

    Public Function GetTMDBbyIMDB(imdbID As String) As Integer
        Return GetTMDBbyIMDB(imdbID, Nothing)
    End Function

    Friend Function GetTMDBbyIMDB(imdbID As String, cancellationPending As Func(Of Boolean)) As Integer
        Return FindTVId(FindExternalSource.Imdb, imdbID, cancellationPending)
    End Function

    Public Function GetTMDBbyTVDB(tvdbId As Integer) As Integer
        Return GetTMDBbyTVDB(tvdbId, Nothing)
    End Function

    Friend Function GetTMDBbyTVDB(tvdbId As Integer, cancellationPending As Func(Of Boolean)) As Integer
        Return FindTVId(FindExternalSource.TvDb, tvdbId.ToString(CultureInfo.InvariantCulture), cancellationPending)
    End Function

    Private Function FindTVId(source As FindExternalSource, externalId As String, cancellationPending As Func(Of Boolean)) As Integer
        Dim client = _client
        Dim result = ResolveRequest(Function(token) client.FindAsync(source, externalId, cancellationToken:=token),
                                    "Find TV ID by " & source.ToString(), cancellationPending)
        Return If(If(result?.TvResults?.Count, 0) > 0, result.TvResults(0).Id, -1)
    End Function

#End Region 'Methods

End Class
