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
Imports Newtonsoft.Json
Imports NLog
Imports System.Diagnostics
Imports TMDbLib.Objects.Search
Imports TMDbLib.Objects.TvShows

Public Class SearchResults_Movie

#Region "Fields"

        Private _Matches As New List(Of MediaContainers.Movie)

#End Region 'Fields

#Region "Properties"

        Public Property Matches() As List(Of MediaContainers.Movie)
            Get
                Return _Matches
            End Get
            Set(ByVal value As List(Of MediaContainers.Movie))
                _Matches = value
            End Set
        End Property

#End Region 'Properties

    End Class

    Public Class SearchResults_MovieSet

#Region "Fields"

        Private _Matches As New List(Of MediaContainers.Movieset)

#End Region 'Fields

#Region "Properties"

        Public Property Matches() As List(Of MediaContainers.Movieset)
            Get
                Return _Matches
            End Get
            Set(ByVal value As List(Of MediaContainers.Movieset))
                _Matches = value
            End Set
        End Property

#End Region 'Properties

    End Class

    Public Class SearchResults_TVShow

#Region "Fields"

        Private _Matches As New List(Of MediaContainers.TVShow)

#End Region 'Fields

#Region "Properties"

        Public Property Matches() As List(Of MediaContainers.TVShow)
            Get
                Return _Matches
            End Get
            Set(ByVal value As List(Of MediaContainers.TVShow))
                _Matches = value
            End Set
        End Property

#End Region 'Properties

    End Class

Public Class Scraper

#Region "Fields"

    Shared _Logger As Logger = LogManager.GetCurrentClassLogger()

    Private _client As TMDbLib.Client.TMDbClient  'preferred language
    Private _clientE As TMDbLib.Client.TMDbClient 'english language
    Private ReadOnly _createClient As Func(Of String, TMDbLib.Client.TMDbClient)
    Private ReadOnly _requestTimeout As TimeSpan
    Private Const MaxCachedEpisodeDetails As Integer = 1024
    Private ReadOnly _episodeCatalogLifetime As TimeSpan
    Private ReadOnly _episodeDetails As New Dictionary(Of (Client As TMDbLib.Client.TMDbClient, Language As String, Show As Integer,
                                                           Season As Integer, Episode As Integer, Methods As TvEpisodeMethods),
                                                         (Expires As Long, SeasonSummary As String, Detail As TvEpisode))
    Private ReadOnly _requestContext As New System.Threading.AsyncLocal(Of MetadataRequestContext)
    Private ReadOnly _initializationLock As New Object
    Private _initialization As Task(Of Tuple(Of TMDbLib.Client.TMDbClient, TMDbLib.Client.TMDbClient))
    Private _initializationKey As String
    Private _initializationEnglishFallback As Boolean
    Private _retryConfigurationAfterUtc As DateTime = DateTime.MaxValue
    Private _addonSettings As TMDB_Data.SpecialSettings
    Private _sPoster As String = String.Empty

    Friend WithEvents bwTMDB As New ComponentModel.BackgroundWorker

#End Region 'Fields

#Region "Properties"

    Public Property DefaultLanguage As String
        Get
            Return _client.DefaultLanguage
        End Get
        Set(value As String)
            _client.DefaultLanguage = value
        End Set
    End Property

    Public ReadOnly Property IsClientCreated As Boolean
        Get
            SyncLock _initializationLock
                Return _initialization IsNot Nothing AndAlso
                    _initialization.Status = TaskStatus.RanToCompletion AndAlso
                    _initialization.Result IsNot Nothing AndAlso
                    ReferenceEquals(_client, _initialization.Result.Item1)
            End SyncLock
        End Get
    End Property

#End Region 'Properties

#Region "Enumerations"

    Private Enum SearchType
        Movies = 0
        Details = 1
        SearchDetails_Movie = 2
        MovieSets = 3
        SearchDetails_MovieSet = 4
        TVShows = 5
        SearchDetails_TVShow = 6
    End Enum

#End Region 'Enumerations

#Region "Events"

    Public Event SearchInfoDownloaded_Movie(ByVal strPoster As String, ByVal sInfo As MediaContainers.Movie)
    Public Event SearchInfoDownloaded_MovieSet(ByVal strPoster As String, ByVal sInfo As MediaContainers.Movieset)
    Public Event SearchInfoDownloaded_TVShow(ByVal strPoster As String, ByVal sInfo As MediaContainers.TVShow)

    Public Event SearchResultsDownloaded_Movie(ByVal mResults As SearchResults_Movie)
    Public Event SearchResultsDownloaded_MovieSet(ByVal mResults As SearchResults_MovieSet)
    Public Event SearchResultsDownloaded_TVShow(ByVal mResults As SearchResults_TVShow)

#End Region 'Events

#Region "Methods"

    Public Sub New()
        Me.New(Function(key) New TMDbLib.Client.TMDbClient(key, serializer:=New MoviePreviewSerializer()),
               TimeSpan.FromSeconds(8), TimeSpan.FromMinutes(5))
    End Sub

    Friend Sub New(createClient As Func(Of String, TMDbLib.Client.TMDbClient))
        Me.New(createClient, TimeSpan.FromSeconds(8))
    End Sub

    Friend Sub New(createClient As Func(Of String, TMDbLib.Client.TMDbClient), requestTimeout As TimeSpan)
        Me.New(createClient, requestTimeout, TimeSpan.Zero)
    End Sub

    Friend Sub New(createClient As Func(Of String, TMDbLib.Client.TMDbClient), requestTimeout As TimeSpan, episodeCatalogLifetime As TimeSpan)
        _createClient = createClient
        _requestTimeout = requestTimeout
        _episodeCatalogLifetime = episodeCatalogLifetime
    End Sub

    Friend Function BeginRequests(cancellationPending As Func(Of Boolean), Optional tvLanguage As String = Nothing) As MetadataRequestContext
        Return New MetadataRequestContext(_requestContext, cancellationPending, tvLanguage)
    End Function

    Friend Function EnsureTVAPI(settings As TMDB_Data.SpecialSettings) As Boolean
        If Not EnsureAPI(settings) Then Return False
        SyncLock _initializationLock
            If _initializationKey <> settings.APIKey OrElse _initializationEnglishFallback <> settings.FallBackEng Then Return False
            Dim context = _requestContext.Value
            context.TVClients = Tuple.Create(_client, _clientE)
            context.TVFallback = settings.FallBackEng
        End SyncLock
        Return True
    End Function

    Friend ReadOnly Property RequestFailed As Boolean
        Get
            Return _requestContext.Value IsNot Nothing AndAlso _requestContext.Value.Failed
        End Get
    End Property

    Friend NotInheritable Class MetadataRequestContext
        Implements IDisposable

        Private ReadOnly _slot As System.Threading.AsyncLocal(Of MetadataRequestContext)
        Private ReadOnly _previous As MetadataRequestContext
        Public ReadOnly CancellationPending As Func(Of Boolean)
        Public ReadOnly TVLanguage As String
        Public Property TVClients As Tuple(Of TMDbLib.Client.TMDbClient, TMDbLib.Client.TMDbClient)
        Public Property TVFallback As Boolean?
        Public Property Failed As Boolean

        Public Sub New(slot As System.Threading.AsyncLocal(Of MetadataRequestContext), cancellationPending As Func(Of Boolean), tvLanguage As String)
            _slot = slot
            _previous = slot.Value
            Me.CancellationPending = cancellationPending
            Me.TVLanguage = tvLanguage
            slot.Value = Me
        End Sub

        Public Sub Dispose() Implements IDisposable.Dispose
            _slot.Value = _previous
        End Sub
    End Class

    Private ReadOnly Property TVClient As TMDbLib.Client.TMDbClient
        Get
            Return If(_requestContext.Value?.TVClients?.Item1, _client)
        End Get
    End Property

    Private ReadOnly Property TVEnglishClient As TMDbLib.Client.TMDbClient
        Get
            Return If(_requestContext.Value?.TVClients?.Item2, _clientE)
        End Get
    End Property

    Private ReadOnly Property TVLanguage As String
        Get
            Return If(_requestContext.Value?.TVLanguage, TVClient?.DefaultLanguage)
        End Get
    End Property

    Public Function CreateAPI(addonSettings As TMDB_Data.SpecialSettings) As Task
        Return EnsureAPIAsync(addonSettings, retryFailed:=True)
    End Function

    Friend Function EnsureAPI(addonSettings As TMDB_Data.SpecialSettings) As Boolean
        ThrowIfCancelled()
        Dim pending = EnsureAPIAsync(addonSettings, retryFailed:=False)
        While Task.WaitAny({pending}, 50) = -1
            ThrowIfCancelled()
        End While
        ThrowIfCancelled()
        Return pending.GetAwaiter().GetResult()
    End Function

    Private Async Function EnsureAPIAsync(addonSettings As TMDB_Data.SpecialSettings, retryFailed As Boolean) As Task(Of Boolean)
        Dim key = addonSettings.APIKey
        Dim englishFallback = addonSettings.FallBackEng
        Dim pending As Task(Of Tuple(Of TMDbLib.Client.TMDbClient, TMDbLib.Client.TMDbClient))
        SyncLock _initializationLock
            If _initialization Is Nothing OrElse _initializationKey <> key OrElse _initializationEnglishFallback <> englishFallback OrElse
                (_initialization.Status = TaskStatus.RanToCompletion AndAlso _initialization.Result Is Nothing AndAlso
                 (retryFailed OrElse DateTime.UtcNow >= _retryConfigurationAfterUtc)) Then
                _initializationKey = key
                _initializationEnglishFallback = englishFallback
                _retryConfigurationAfterUtc = DateTime.MaxValue
                _initialization = Task.Run(Function() InitializeClients(key, englishFallback))
            End If
            pending = _initialization
        End SyncLock

        Dim clients = Await pending.ConfigureAwait(False)
        SyncLock _initializationLock
            If pending IsNot _initialization Then Return False
            If clients Is Nothing Then
                ' Let transient failures recover without retrying for every movie in a batch.
                If _retryConfigurationAfterUtc = DateTime.MaxValue AndAlso Not String.IsNullOrWhiteSpace(key) Then
                    _retryConfigurationAfterUtc = DateTime.UtcNow.AddMinutes(1)
                End If
                Return False
            End If
            _addonSettings = addonSettings
            _clientE = clients.Item2
            _client = clients.Item1
            Return True
        End SyncLock
    End Function

    Private Async Function InitializeClients(key As String, englishFallback As Boolean) As Task(Of Tuple(Of TMDbLib.Client.TMDbClient, TMDbLib.Client.TMDbClient))
        If String.IsNullOrWhiteSpace(key) Then
            _Logger.Warn("[TMDB_Data] [CreateAPI] No API key available")
            Return Nothing
        End If

        Try
            Dim client = _createClient(key)
            Dim response As TMDbLib.Objects.Configuration.APIConfiguration
            Using deadline As New System.Threading.CancellationTokenSource(_requestTimeout)
                response = Await client.GetAPIConfiguration(deadline.Token).ConfigureAwait(False)
            End Using
            If response?.Images Is Nothing Then
                _Logger.Warn("[TMDB_Data] [CreateAPI] No usable TMDb configuration returned")
                Return Nothing
            End If
            Dim images = response.Images
            Dim config As New TMDbLib.Objects.General.TMDbConfig With {
                .ChangeKeys = response.ChangeKeys,
                .Images = New TMDbLib.Objects.General.ConfigImageTypes With {
                    .BaseUrl = images.BaseUrl, .SecureBaseUrl = images.SecureBaseUrl, .BackdropSizes = images.BackdropSizes,
                    .LogoSizes = images.LogoSizes, .PosterSizes = images.PosterSizes, .ProfileSizes = images.ProfileSizes,
                    .StillSizes = images.StillSizes
                }
            }
            client.SetConfig(config)
            client.MaxRetryCount = 2

            Dim englishClient = client
            If englishFallback Then
                englishClient = _createClient(key)
                englishClient.SetConfig(config)
                englishClient.DefaultLanguage = "en-US"
                englishClient.MaxRetryCount = 2
            End If
            _Logger.Trace("[TMDB_Data] [CreateAPI] TMDb configuration ready")
            Return Tuple.Create(client, englishClient)
        Catch ex As Exception
            _Logger.Warn("[TMDB_Data] [CreateAPI] Configuration retrieval failed: {0}", ex.GetType().Name)
            Return Nothing
        End Try
    End Function

    Private Function IsCancelled() As Boolean
        Dim callback = _requestContext.Value?.CancellationPending
        Return bwTMDB.CancellationPending OrElse (callback IsNot Nothing AndAlso callback())
    End Function

    Friend Sub ThrowIfCancelled()
        If IsCancelled() Then Throw New OperationCanceledException()
    End Sub

    Private Function ResolveRequest(Of T As Class)(request As Func(Of System.Threading.CancellationToken, Task(Of T)),
                                                     operation As String) As T
        ThrowIfCancelled()
        Dim elapsed = Stopwatch.StartNew()
        Dim completed As Boolean
        Using deadline As New System.Threading.CancellationTokenSource(_requestTimeout)
            Try
                Dim pending = Task.Run(Function() request(deadline.Token))
                While Task.WaitAny({pending}, 50) = -1
                    If IsCancelled() Then deadline.Cancel()
                End While
                ThrowIfCancelled()
                Dim response = pending.GetAwaiter().GetResult()
                completed = True
                Return response
            Catch ex As Exception
                ThrowIfCancelled()
                If _requestContext.Value IsNot Nothing Then _requestContext.Value.Failed = True
                Dim reason = If(deadline.IsCancellationRequested, "request deadline exceeded", ex.GetBaseException().GetType().Name)
                _Logger.Warn("[TMDB_Data] {0} failed: {1}", operation, reason)
                Return Nothing
            Finally
                _Logger.Trace("[TMDB_Data] Metadata request operation={0}; completed={1}; elapsedMs={2}",
                              operation, completed, elapsed.ElapsedMilliseconds)
            End Try
        End Using
    End Function

    Private Function CanUseEnglishFallback() As Boolean
        Return If(_requestContext.Value?.TVFallback, _addonSettings.FallBackEng) AndAlso
            Not String.Equals(TVLanguage, "en-US", StringComparison.OrdinalIgnoreCase)
    End Function

    Private Function EnglishFallback(Of T As Class)(request As Func(Of System.Threading.CancellationToken, Task(Of T)),
                                                      operation As String) As Lazy(Of T)
        ' Memoize a no-result as well as a successful response.
        Return New Lazy(Of T)(Function() If(CanUseEnglishFallback(), ResolveRequest(request, operation), Nothing))
    End Function

    Private Sub bwTMDB_DoWork(ByVal sender As Object, ByVal e As System.ComponentModel.DoWorkEventArgs) Handles bwTMDB.DoWork
        Dim Args As Arguments = DirectCast(e.Argument, Arguments)
        '' The rule is that if there is a tt is an IMDB otherwise is a TMDB

        Try
        Select Case Args.Search
            Case SearchType.Movies
                Dim r As SearchResults_Movie = SearchMovie(Args.Parameter, Args.Year)
                e.Result = New Results With {.ResultType = SearchType.Movies, .Result = r}

            Case SearchType.MovieSets
                Dim r As SearchResults_MovieSet = SearchMovieSet(Args.Parameter)
                e.Result = New Results With {.ResultType = SearchType.MovieSets, .Result = r}

            Case SearchType.TVShows
                Dim r As SearchResults_TVShow = SearchTVShow(Args.Parameter)
                e.Result = New Results With {.ResultType = SearchType.TVShows, .Result = r}

            Case SearchType.SearchDetails_Movie
                Dim r As MediaContainers.Movie = GetInfo_Movie(Args.Parameter, Args.ScrapeOptions, True)
                e.Result = New Results With {.ResultType = SearchType.SearchDetails_Movie, .Result = r}

            Case SearchType.SearchDetails_MovieSet
                Dim intTmdbId As Integer = -1
                If Integer.TryParse(Args.Parameter, intTmdbId) Then
                    Dim r As MediaContainers.Movieset = GetInfo_Movieset(intTmdbId, Args.ScrapeOptions, True)
                    e.Result = New Results With {.ResultType = SearchType.SearchDetails_MovieSet, .Result = r}
                Else
                    e.Result = New Results With {.ResultType = SearchType.SearchDetails_MovieSet, .Result = Nothing}
                End If

            Case SearchType.SearchDetails_TVShow
                Dim intTmdbId As Integer = -1
                If Integer.TryParse(Args.Parameter, intTmdbId) Then
                    Dim r As MediaContainers.TVShow = GetInfo_TVShow(intTmdbId, Args.ScrapeModifiers, Args.ScrapeOptions, True)
                    e.Result = New Results With {.ResultType = SearchType.SearchDetails_TVShow, .Result = r}
                Else
                    e.Result = New Results With {.ResultType = SearchType.SearchDetails_TVShow, .Result = Nothing}
                End If
        End Select
        Catch ex As OperationCanceledException When bwTMDB.CancellationPending
            e.Cancel = True
        Catch ex As Exception
            ' Log the exception type only. Transport messages can include authenticated URLs.
            Dim cause = ex.GetBaseException()
            _Logger.Warn("TMDb lookup failed ({0}): {1}", Args.Search, cause.GetType().FullName)
            e.Result = New Results With {.ResultType = Args.Search}
        End Try
        If bwTMDB.CancellationPending Then e.Cancel = True
    End Sub

    Private Sub bwTMDB_RunWorkerCompleted(ByVal sender As Object, ByVal e As System.ComponentModel.RunWorkerCompletedEventArgs) Handles bwTMDB.RunWorkerCompleted
        If e.Error IsNot Nothing Then
            _Logger.Warn("TMDb worker failed: {0}", e.Error.GetBaseException().GetType().FullName)
            Return
        End If
        If e.Cancelled OrElse e.Result Is Nothing Then Return
        Dim Res As Results = DirectCast(e.Result, Results)

        Select Case Res.ResultType
            Case SearchType.Movies
                RaiseEvent SearchResultsDownloaded_Movie(DirectCast(Res.Result, SearchResults_Movie))

            Case SearchType.MovieSets
                RaiseEvent SearchResultsDownloaded_MovieSet(DirectCast(Res.Result, SearchResults_MovieSet))

            Case SearchType.TVShows
                RaiseEvent SearchResultsDownloaded_TVShow(DirectCast(Res.Result, SearchResults_TVShow))

            Case SearchType.SearchDetails_Movie
                Dim movieInfo As MediaContainers.Movie = DirectCast(Res.Result, MediaContainers.Movie)
                RaiseEvent SearchInfoDownloaded_Movie(_sPoster, movieInfo)

            Case SearchType.SearchDetails_MovieSet
                Dim moviesetInfo As MediaContainers.Movieset = DirectCast(Res.Result, MediaContainers.Movieset)
                RaiseEvent SearchInfoDownloaded_MovieSet(_sPoster, moviesetInfo)

            Case SearchType.SearchDetails_TVShow
                Dim showInfo As MediaContainers.TVShow = DirectCast(Res.Result, MediaContainers.TVShow)
                RaiseEvent SearchInfoDownloaded_TVShow(_sPoster, showInfo)
        End Select
    End Sub

    Public Sub CancelAsync()
        If bwTMDB.IsBusy Then bwTMDB.CancelAsync()

        While bwTMDB.IsBusy
            Application.DoEvents()
            Threading.Thread.Sleep(50)
        End While
    End Sub

    Public Sub GetMovieID(ByVal DBMovie As Database.DBElement)
        Dim strUniqueID As String = String.Empty
        If DBMovie.Movie.UniqueIDs.TMDbIdSpecified Then
            strUniqueID = DBMovie.Movie.UniqueIDs.TMDbId.ToString
        ElseIf DBMovie.Movie.UniqueIDs.IMDbIdSpecified Then
            strUniqueID = DBMovie.Movie.UniqueIDs.IMDbId
        End If

        If Not String.IsNullOrEmpty(strUniqueID) Then
            Dim Movie As TMDbLib.Objects.Movies.Movie
            Dim APIResult As Task(Of TMDbLib.Objects.Movies.Movie)
            APIResult = Task.Run(Function() TimeMovieRequest("GetMovieAsync", Function() _client.GetMovieAsync(strUniqueID)))

            Movie = APIResult.Result
            If Movie Is Nothing OrElse Movie.Id = 0 Then Return

            DBMovie.Movie.UniqueIDs.TMDbId = Movie.Id
        End If
    End Sub

    Public Function GetMovieID(ByVal imdbId As String) As Integer
        Dim Movie = ResolveRequest(Function(token) _client.GetMovieAsync(imdbId, cancellationToken:=token), "Find movie by IMDb ID")
        If Movie Is Nothing OrElse Movie.Id = 0 Then Return -1

        Return Movie.Id
    End Function

    Public Function GetMovieCollectionID(ByVal imdbId As String) As Integer
        Dim Movie As TMDbLib.Objects.Movies.Movie

        Dim APIResult As Task(Of TMDbLib.Objects.Movies.Movie)
        APIResult = Task.Run(Function() TimeMovieRequest("GetMovieAsync", Function() _client.GetMovieAsync(imdbId)))

        Movie = APIResult.Result
        If Movie Is Nothing Then Return -1

        If Movie.BelongsToCollection IsNot Nothing AndAlso Movie.BelongsToCollection.Id > 0 Then
            Return Movie.BelongsToCollection.Id
        Else
            Return -1
        End If
    End Function

    ''' <returns>Nothing if the movie belongs to no collection or TMDB does not answer</returns>
    Friend Function GetMovieCollection(imdbIdOrTmdbId As String, language As String) As MovieCollections.Collection
        Dim client = _client
        'the default of two connections for a website would make the check of a whole library slow
        Dim address = Net.ServicePointManager.FindServicePoint(New Uri("https://api.themoviedb.org"))
        If address.ConnectionLimit < 8 Then address.ConnectionLimit = 8
        Dim tmdbId As Integer
        Dim movie = If(Integer.TryParse(imdbIdOrTmdbId, tmdbId),
                       ResolveRequest(Function(token) client.GetMovieAsync(tmdbId, language, Nothing, TMDbLib.Objects.Movies.MovieMethods.Undefined, token), "GetMovie (collection)"),
                       ResolveRequest(Function(token) client.GetMovieAsync(imdbIdOrTmdbId, language, Nothing, TMDbLib.Objects.Movies.MovieMethods.Undefined, token), "GetMovie (collection)"))
        Dim found = movie?.BelongsToCollection
        If found Is Nothing OrElse found.Id <= 0 OrElse String.IsNullOrWhiteSpace(found.Name) Then Return Nothing
        Return New MovieCollections.Collection With {.ID = found.Id, .Name = found.Name.Trim}
    End Function
    ''' <summary>
    '''  Scrape MovieDetails from TMDB
    ''' </summary>
    ''' <param name="tmdbIdOrImdbId">TMDBID or ID (IMDB ID starts with "tt") of movie to be scraped</param>
    ''' <param name="GetPoster">Scrape posters for the movie?</param>
    ''' <returns>True: success, false: no success</returns>
    Public Function GetInfo_Movie(ByVal tmdbIdOrImdbId As String, ByVal FilteredOptions As Structures.ScrapeOptions, ByVal GetPoster As Boolean) As MediaContainers.Movie
        Return GetMovieDetails(tmdbIdOrImdbId, FilteredOptions, GetPoster, Nothing, True)
    End Function

    Friend Function GetInfo_MovieById(id As String, options As Structures.ScrapeOptions, language As String) As MediaContainers.Movie
        Return GetMovieDetails(id, options, False, If(language, String.Empty), False)
    End Function

    Private Function GetMovieDetails(tmdbIdOrImdbId As String, FilteredOptions As Structures.ScrapeOptions, GetPoster As Boolean,
                                     requestLanguage As String, checkSearchCancellation As Boolean) As MediaContainers.Movie
        If String.IsNullOrEmpty(tmdbIdOrImdbId) Then Return Nothing

        Dim methods As TMDbLib.Objects.Movies.MovieMethods
        If FilteredOptions.bMainActors OrElse FilteredOptions.bMainDirectors OrElse FilteredOptions.bMainWriters Then
            methods = methods Or TMDbLib.Objects.Movies.MovieMethods.Credits
        End If
        If FilteredOptions.bMainCertifications Then methods = methods Or TMDbLib.Objects.Movies.MovieMethods.Releases
        If FilteredOptions.bMainTrailer Then methods = methods Or TMDbLib.Objects.Movies.MovieMethods.Videos
        Dim preview = Master.eSettings.MovieScraperMergePreview OrElse Master.eSettings.MovieScraperApplyVerifiedMerge
        If preview AndAlso (FilteredOptions.bMainTitle OrElse FilteredOptions.bMainPlot OrElse FilteredOptions.bMainTagline) Then
            methods = methods Or TMDbLib.Objects.Movies.MovieMethods.Translations
        End If

        Dim client As TMDbLib.Client.TMDbClient
        Dim englishClient As TMDbLib.Client.TMDbClient
        Dim apiKey As String
        Dim englishFallback As Boolean
        Dim secondLanguage As String
        SyncLock _initializationLock
            client = _client
            englishClient = _clientE
            apiKey = _addonSettings.APIKey
            englishFallback = _addonSettings.FallBackEng
            secondLanguage = _addonSettings.SecondLanguage
        End SyncLock
        Dim language = If(requestLanguage, client.DefaultLanguage)
        Dim useEnglish = englishFallback AndAlso Not String.Equals(language, "en-US", StringComparison.OrdinalIgnoreCase)
        Dim requestCountry = client.DefaultCountry
        Dim result As TMDbLib.Objects.Movies.Movie
        Dim tmdbId As Integer
        If tmdbIdOrImdbId.StartsWith("tt", StringComparison.OrdinalIgnoreCase) Then
            result = ResolveRequest(Function(token) client.GetMovieAsync(tmdbIdOrImdbId, language, requestCountry, methods, token), "GetMovie")
        ElseIf Integer.TryParse(tmdbIdOrImdbId, tmdbId) Then
            result = ResolveRequest(Function(token) client.GetMovieAsync(tmdbId, language, requestCountry, methods, token), "GetMovie")
        Else
            Return Nothing
        End If
        If result Is Nothing OrElse result.Id <= 0 Then Return Nothing

        Dim englishLanguage = englishClient?.DefaultLanguage
        Dim englishCountry = englishClient?.DefaultCountry
        Dim fallbackMethods = methods And (TMDbLib.Objects.Movies.MovieMethods.Videos Or TMDbLib.Objects.Movies.MovieMethods.Translations)
        Dim fallback As New Lazy(Of TMDbLib.Objects.Movies.Movie)(
            Function() If(useEnglish, ResolveRequest(Function(token) englishClient.GetMovieAsync(result.Id, englishLanguage, englishCountry, fallbackMethods, token),
                                                     "GetMovie (English fallback)"), Nothing))
        Dim nMovie As New MediaContainers.Movie With {.Scrapersource = "TMDB"}
        Dim fieldLanguages As Dictionary(Of String, String) = Nothing
        If preview Then
            fieldLanguages = New Dictionary(Of String, String)(StringComparer.Ordinal)
            nMovie.ScrapedFieldLanguages = fieldLanguages
        End If

        'IDs
        nMovie.UniqueIDs.TMDbId = Result.Id
        If Result.ImdbId IsNot Nothing Then nMovie.UniqueIDs.IMDbId = Result.ImdbId

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Cast (Actors)
        If FilteredOptions.bMainActors Then
            If Result.Credits IsNot Nothing AndAlso Result.Credits.Cast IsNot Nothing Then
                For Each aCast As TMDbLib.Objects.Movies.Cast In Result.Credits.Cast
                    nMovie.Actors.Add(New MediaContainers.Person With {
                                      .Name = aCast.Name,
                                      .Role = aCast.Character,
                                      .URLOriginal = If(Not String.IsNullOrEmpty(aCast.ProfilePath), String.Concat(client.Config.Images.BaseUrl, "original", aCast.ProfilePath), String.Empty),
                                      .TMDbId = CStr(aCast.Id)
                                      })
                Next
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Certifications
        If FilteredOptions.bMainCertifications Then
            If Result.Releases IsNot Nothing AndAlso Result.Releases.Countries IsNot Nothing AndAlso Result.Releases.Countries.Count > 0 Then
                For Each cCountry In Result.Releases.Countries
                    If Not String.IsNullOrEmpty(cCountry.Certification) Then
                        Dim Country = Localization.Countries.Items.FirstOrDefault(Function(l) l.Alpha2 = cCountry.Iso_3166_1)
                        If Country IsNot Nothing AndAlso Country.Name IsNot Nothing AndAlso Not String.IsNullOrEmpty(Country.Name) Then
                            nMovie.Certifications.Add(String.Concat(Country.Name, ":", cCountry.Certification))
                        Else
                            _Logger.Warn("Unhandled certification country encountered: {0}", cCountry.Iso_3166_1)
                        End If
                    End If
                Next
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Collection ID
        If FilteredOptions.bMainCollectionID Then
            If Result.BelongsToCollection IsNot Nothing AndAlso Result.BelongsToCollection.Id > 0 Then
                nMovie.UniqueIDs.TMDbCollectionId = Result.BelongsToCollection.Id
                Dim nFullMovieSetInfo = GetCollectionDetails(Result.BelongsToCollection.Id,
                                                            New Structures.ScrapeOptions With {.bMainPlot = True, .bMainTitle = True},
                                                            False, client, englishClient, language, useEnglish, checkSearchCancellation)
                If nFullMovieSetInfo IsNot Nothing Then
                    nMovie.Sets.Add(New MediaContainers.MoviesetDetails With {
                                    .Plot = nFullMovieSetInfo.Plot,
                                    .Title = nFullMovieSetInfo.Title,
                                    .UniqueIDs = nFullMovieSetInfo.UniqueIDs
                                    })
                End If
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Countries
        If FilteredOptions.bMainCountries Then
            If Result.ProductionCountries IsNot Nothing AndAlso Result.ProductionCountries.Count > 0 Then
                For Each aContry As TMDbLib.Objects.General.ProductionCountry In Result.ProductionCountries
                    nMovie.Countries.Add(aContry.Name)
                Next
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Director / Writer
        If FilteredOptions.bMainDirectors OrElse FilteredOptions.bMainWriters Then
            If Result.Credits IsNot Nothing AndAlso Result.Credits.Crew IsNot Nothing Then
                For Each aCrew As TMDbLib.Objects.General.Crew In Result.Credits.Crew
                    If FilteredOptions.bMainDirectors AndAlso aCrew.Department = "Directing" AndAlso aCrew.Job = "Director" Then
                        nMovie.Directors.Add(aCrew.Name)
                    End If
                    If FilteredOptions.bMainWriters AndAlso aCrew.Department = "Writing" AndAlso (aCrew.Job = "Author" OrElse aCrew.Job = "Screenplay" OrElse aCrew.Job = "Writer") Then
                        nMovie.Credits.Add(aCrew.Name)
                    End If
                Next
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Genres
        If FilteredOptions.bMainGenres Then
            If If(Result.Genres?.Count, 0) > 0 Then
                nMovie.Genres.AddRange(Result.Genres.Select(Function(f) f.Name))
            ElseIf fallback.Value IsNot Nothing AndAlso If(fallback.Value.Genres?.Count, 0) > 0 Then
                nMovie.Genres.AddRange(fallback.Value.Genres.Select(Function(f) f.Name))
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'OriginalLanguage
        nMovie.OriginalLanguage = GetOriginalLanguage(Result.OriginalLanguage)

        'OriginalTitle
        If FilteredOptions.bMainOriginalTitle Then
            nMovie.OriginalTitle = Result.OriginalTitle
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Plot
        If FilteredOptions.bMainPlot Then
            If Result.Overview IsNot Nothing AndAlso Not String.IsNullOrEmpty(Result.Overview) Then
                nMovie.Plot = Result.Overview
                If fieldLanguages IsNot Nothing Then fieldLanguages("Plot") = ReturnedLanguage(Result, nMovie.Plot, Function(d) d.Overview)
            ElseIf fallback.Value IsNot Nothing AndAlso fallback.Value.Overview IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Overview) Then
                nMovie.Plot = fallback.Value.Overview
                If fieldLanguages IsNot Nothing Then fieldLanguages("Plot") = ReturnedLanguage(fallback.Value, nMovie.Plot, Function(d) d.Overview)
            ElseIf Not String.IsNullOrEmpty(secondLanguage) Then
                Dim translated = ResolveRequest(Function(token) client.GetMovieAsync(result.Id, language, requestCountry, TMDbLib.Objects.Movies.MovieMethods.Translations, token), "GetMovie (translations)")
                nMovie.PlotInSecondLanguage = PickOverview(translated?.Translations?.Translations, language, secondLanguage)
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Posters (only for SearchResult dialog, auto fallback to "en" by TMDB)
        If GetPoster Then
            If Result.PosterPath IsNot Nothing AndAlso Not String.IsNullOrEmpty(Result.PosterPath) Then
                _sPoster = String.Concat(client.Config.Images.BaseUrl, "w92", Result.PosterPath)
            Else
                _sPoster = String.Empty
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Premiered
        If FilteredOptions.bMainPremiered Then
            Dim nDate As Date? = Nothing
            If Result.ReleaseDate.HasValue Then
                nDate = Result.ReleaseDate.Value
            ElseIf fallback.Value IsNot Nothing AndAlso fallback.Value.ReleaseDate.HasValue Then
                nDate = fallback.Value.ReleaseDate.Value
            End If
            If nDate.HasValue Then
                'always save date in same date format not depending on users language setting!
                nMovie.Premiered = nDate.Value.ToString("yyyy-MM-dd")
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Rating
        If FilteredOptions.bMainRating Then
            nMovie.Ratings.Add(New MediaContainers.RatingDetails With {
                               .Max = 10,
                               .Type = "themoviedb",
                               .Value = Result.VoteAverage,
                               .Votes = Result.VoteCount
                               })
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Runtime
        If FilteredOptions.bMainRuntime Then
            If Result.Runtime IsNot Nothing Then
                nMovie.Runtime = CStr(Result.Runtime)
            ElseIf fallback.Value IsNot Nothing AndAlso fallback.Value.Runtime IsNot Nothing Then
                nMovie.Runtime = CStr(fallback.Value.Runtime)
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Studios
        If FilteredOptions.bMainStudios Then
            If If(Result.ProductionCompanies?.Count, 0) > 0 Then
                nMovie.Studios.AddRange(Result.ProductionCompanies.Select(Function(f) f.Name))
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Tagline
        If FilteredOptions.bMainTagline Then
            If Result.Tagline IsNot Nothing AndAlso Not String.IsNullOrEmpty(Result.Tagline) Then
                nMovie.Tagline = Result.Tagline
                If fieldLanguages IsNot Nothing Then fieldLanguages("Tagline") = ReturnedLanguage(Result, nMovie.Tagline, Function(d) d.Tagline)
            ElseIf fallback.Value IsNot Nothing AndAlso fallback.Value.Tagline IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Tagline) Then
                nMovie.Tagline = fallback.Value.Tagline
                If fieldLanguages IsNot Nothing Then fieldLanguages("Tagline") = ReturnedLanguage(fallback.Value, nMovie.Tagline, Function(d) d.Tagline)
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Title
        If FilteredOptions.bMainTitle Then
            If Not String.IsNullOrEmpty(Result.Title) Then
                nMovie.Title = Result.Title
                If fieldLanguages IsNot Nothing Then fieldLanguages("Title") = ReturnedLanguage(Result, nMovie.Title, Function(d) d.Name, isTitle:=True)
            ElseIf fallback.Value IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Title) Then
                nMovie.Title = fallback.Value.Title
                If fieldLanguages IsNot Nothing Then fieldLanguages("Title") = ReturnedLanguage(fallback.Value, nMovie.Title, Function(d) d.Name, isTitle:=True)
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Trailer
        If FilteredOptions.bMainTrailer Then
            ThrowIfCancelled()
            If tmdbId <= 0 OrElse tmdbId = result.Id Then ShareTrailerCatalog(result, apiKey, language, requestCountry)
            Dim nTrailers As New List(Of TMDbLib.Objects.General.Video)
            If If(Result.Videos?.Results?.Count, 0) > 0 Then
                nTrailers = Result.Videos.Results
            Else
                Dim english = fallback.Value
                If english?.Id = result.Id Then ShareTrailerCatalog(english, apiKey, englishLanguage, englishCountry)
                If If(english?.Videos?.Results?.Count, 0) > 0 Then nTrailers = english.Videos.Results
            End If

            Dim nTrailer = nTrailers.FirstOrDefault(Function(aTrailer) aTrailer IsNot Nothing AndAlso
                                                        String.Equals(aTrailer.Site, "YouTube", StringComparison.OrdinalIgnoreCase) AndAlso
                                                        String.Equals(aTrailer.Type, "Trailer", StringComparison.OrdinalIgnoreCase) AndAlso
                                                        Not String.IsNullOrEmpty(aTrailer.Key))
            If nTrailer Is Nothing Then
                nTrailer = nTrailers.FirstOrDefault(Function(aTrailer) aTrailer IsNot Nothing AndAlso
                                                        String.Equals(aTrailer.Site, "YouTube", StringComparison.OrdinalIgnoreCase) AndAlso
                                                        Not String.IsNullOrEmpty(aTrailer.Key))
            End If
            If nTrailer IsNot Nothing Then
                nMovie.Trailer = String.Concat("http://www.youtube.com/watch?v=", nTrailer.Key)
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        Return nMovie
    End Function

    ''' <summary>
    ''' TMDb uses "xx" for titles without spoken language and "cn" for Cantonese, neither is a language code Kodi accepts
    ''' </summary>
    Private Shared Function GetOriginalLanguage(value As String) As String
        If String.IsNullOrWhiteSpace(value) OrElse value = "xx" Then Return String.Empty
        Return If(value = "cn", "zh", value)
    End Function

    ''' <summary>
    ''' Finds a description if there is none in the language of the movie: first in the same language of another country, then in the second language
    ''' </summary>
    Friend Shared Function PickOverview(translations As IEnumerable(Of TMDbLib.Objects.General.Translation), language As String, secondLanguage As String) As String
        If translations Is Nothing Then Return String.Empty
        Dim available = translations.Where(Function(f) Not String.IsNullOrWhiteSpace(f?.Data?.Overview)).ToList
        For Each wanted In {language, secondLanguage}
            If String.IsNullOrEmpty(wanted) Then Continue For
            Dim code = wanted.Split("-"c)(0)
            Dim matches = available.Where(Function(f) String.Equals(f.Iso_639_1, code, StringComparison.OrdinalIgnoreCase)).ToList
            Dim best = If(matches.FirstOrDefault(Function(f) String.Equals(String.Concat(f.Iso_639_1, "-", f.Iso_3166_1), wanted, StringComparison.OrdinalIgnoreCase)), matches.FirstOrDefault)
            If best IsNot Nothing Then Return best.Data.Overview.Trim
        Next
        Return String.Empty
    End Function

    Private Shared Function ReturnedLanguage(movie As TMDbLib.Objects.Movies.Movie, value As String,
                                             read As Func(Of TMDbLib.Objects.General.TranslationData, String),
                                             Optional isTitle As Boolean = False) As String
        Dim translations = movie.Translations?.Translations
        If String.IsNullOrWhiteSpace(value) OrElse translations Is Nothing Then Return "unknown"
        Dim key = If(isTitle, TitleKey(value), value.Trim())
        ' A catalog may list the same original title in only one translation locale.
        If isTitle AndAlso (String.IsNullOrWhiteSpace(movie.OriginalTitle) OrElse
            String.Equals(key, TitleKey(movie.OriginalTitle), StringComparison.OrdinalIgnoreCase)) Then Return "unknown"
        Dim matches = translations.Where(Function(entry) entry?.Data IsNot Nothing AndAlso
                                                             Not String.IsNullOrWhiteSpace(entry.Iso_639_1) AndAlso
                                                             If(isTitle, String.Equals(key, TitleKey(read(entry.Data)), StringComparison.OrdinalIgnoreCase),
                                                                String.Equals(key, read(entry.Data)?.Trim(), StringComparison.Ordinal))).
            ToArray()
        Dim languages = matches.Select(Function(entry) entry.Iso_639_1).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        If languages.Length <> 1 Then Return "unknown"
        Dim regions = matches.Select(Function(entry) If(entry.Iso_3166_1, "")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        Return "returned:" & languages(0).ToLowerInvariant() &
            If(regions.Length = 1 AndAlso regions(0).Length > 0, "-" & regions(0).ToUpperInvariant(), "")
    End Function

    Private Shared Function TitleKey(value As String) As String
        Return System.Text.RegularExpressions.Regex.Replace(If(value, "").Normalize().Trim(), "\s+", " ")
    End Function

    Private Shared Sub ShareTrailerCatalog(movie As TMDbLib.Objects.Movies.Movie, apiKey As String, language As String, country As String)
        Dim videos = movie.Videos?.Results
        If Not String.IsNullOrEmpty(country) OrElse videos Is Nothing OrElse videos.Any(Function(video) video Is Nothing) Then Return
        TMDbTrailerCatalog.Store(apiKey, movie.Id, language,
            videos.Select(Function(video) New TMDbTrailerCatalog.Video(video.Site, video.Key, video.Iso_639_1, video.Type, video.Name)))
    End Sub

    Public Function GetInfo_Movieset(ByVal tmdbId As Integer, ByVal filteredOptions As Structures.ScrapeOptions, ByVal getPoster As Boolean) As MediaContainers.Movieset
        If tmdbId = -1 Then Return Nothing
        Return GetCollectionDetails(tmdbId, filteredOptions, getPoster, _client, _clientE, Nothing, CanUseEnglishFallback(), True)
    End Function

    Private Function GetCollectionDetails(tmdbId As Integer, filteredOptions As Structures.ScrapeOptions, getPoster As Boolean,
                                          client As TMDbLib.Client.TMDbClient, englishClient As TMDbLib.Client.TMDbClient,
                                          language As String, useEnglish As Boolean, checkSearchCancellation As Boolean) As MediaContainers.Movieset
        If tmdbId = -1 Then Return Nothing
        Dim result = ResolveRequest(Function(token) If(language Is Nothing,
                                                      client.GetCollectionAsync(tmdbId, cancellationToken:=token),
                                                      client.GetCollectionAsync(tmdbId, language, Nothing, cancellationToken:=token)), "GetCollection")
        If result Is Nothing OrElse result.Id <= 0 Then Return Nothing
        Dim fallback As New Lazy(Of TMDbLib.Objects.Collections.Collection)(
            Function() If(useEnglish, ResolveRequest(Function(token) englishClient.GetCollectionAsync(result.Id, cancellationToken:=token),
                                                     "GetCollection (English fallback)"), Nothing))
        Dim nMovieSet As New MediaContainers.Movieset With {
                .UniqueIDs = New MediaContainers.UniqueidContainer(Enums.ContentType.MovieSet) With {.TMDbId = Result.Id}
            }

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Plot
        If filteredOptions.bMainPlot Then
            If Result.Overview IsNot Nothing AndAlso Not String.IsNullOrEmpty(Result.Overview) Then
                nMovieSet.Plot = HttpUtility.HtmlDecode(Result.Overview)
            ElseIf fallback.Value IsNot Nothing AndAlso fallback.Value.Overview IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Overview) Then
                nMovieSet.Plot = HttpUtility.HtmlDecode(fallback.Value.Overview)
            End If
        End If

        If checkSearchCancellation AndAlso bwTMDB.CancellationPending Then Return Nothing

        'Posters (only for SearchResult dialog, auto fallback to "en" by TMDB)
        If getPoster Then
            If Result.PosterPath IsNot Nothing AndAlso Not String.IsNullOrEmpty(Result.PosterPath) Then
                _sPoster = String.Concat(client.Config.Images.BaseUrl, "w92", Result.PosterPath)
            Else
                _sPoster = String.Empty
            End If
        End If

        'Title
        If filteredOptions.bMainTitle Then
            If Not String.IsNullOrEmpty(Result.Name) Then
                nMovieSet.Title = Result.Name
            ElseIf fallback.Value IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Name) Then
                nMovieSet.Title = fallback.Value.Name
            End If
        End If

        Return nMovieSet
    End Function

    Public Function GetInfo_TVEpisode(ByVal showId As Integer, ByVal aired As String, ByRef filteredOptions As Structures.ScrapeOptions) As MediaContainers.EpisodeDetails
        Dim targetDate As Date
        If Not Date.TryParse(aired, targetDate) Then Return Nothing
        Dim ShowInfo As TMDbLib.Objects.TvShows.TvShow

        ShowInfo = ResolveRequest(Function(token) TVClient.GetTvShowAsync(showId, language:=TVLanguage, cancellationToken:=token), String.Format("GetInfo_TVEpisodeByAirDate/GetTvShow: tmdbID={0}, Language={1}", showId, TVLanguage))
        If ShowInfo Is Nothing OrElse ShowInfo.Seasons Is Nothing Then Return Nothing

        Dim match As TMDbLib.Objects.Search.TvSeasonEpisode = Nothing
        For Each seasonNumber In ShowInfo.Seasons.Where(Function(season) season IsNot Nothing).
            Select(Function(season) season.SeasonNumber).Distinct()
            ThrowIfCancelled()
            Dim season = ResolveRequest(Function(token) TVClient.GetTvSeasonAsync(showId, seasonNumber, language:=TVLanguage, cancellationToken:=token),
                                        String.Format("GetInfo_TVEpisodeByAirDate/GetTvSeason: tmdbID={0}, Season={1}, Language={2}", showId, seasonNumber, TVLanguage))
            If season Is Nothing OrElse season.Episodes Is Nothing Then
                _Logger.Trace("[TV Child Identity] episode provider=TMDB result=incomplete-date-catalog")
                Return Nothing
            End If
            For Each candidate In season.Episodes.Where(Function(episode) episode IsNot Nothing AndAlso
                episode.AirDate.HasValue AndAlso episode.AirDate.Value.Date = targetDate.Date)
                If match IsNot Nothing Then
                    _Logger.Trace("[TV Child Identity] episode provider=TMDB result=ambiguous-date")
                    Return Nothing
                End If
                match = candidate
            Next
        Next

        If match Is Nothing Then Return Nothing
        Dim result = GetInfo_TVEpisode(showId, match.SeasonNumber, match.EpisodeNumber, filteredOptions)
        If result IsNot Nothing Then
            result.ConfirmedAirDateLookup = True
            If Not result.AiredSpecified Then result.Aired = targetDate.ToString("yyyy-MM-dd", Globalization.CultureInfo.InvariantCulture)
        End If
        Return result
    End Function

    Public Function GetInfo_TVEpisode(ByVal showId As Integer, ByVal seasonNumber As Integer, ByVal episodeNumber As Integer, ByRef filteredOptions As Structures.ScrapeOptions) As MediaContainers.EpisodeDetails
        ForgetEpisodeDetail(showId, seasonNumber, episodeNumber)
        Dim result = RequestTVEpisode(showId, seasonNumber, episodeNumber, EpisodeMethods(filteredOptions))
        If result Is Nothing Then Return Nothing
        Dim episode = MapTVEpisode(showId, result, filteredOptions, captureEvidence:=True)
        If result.SeasonNumber = seasonNumber AndAlso result.EpisodeNumber = episodeNumber Then
            episode.ScrapedParentIds = New MediaContainers.UniqueidContainer(Enums.ContentType.TVShow) With {.TMDbId = showId}
        End If
        Return episode
    End Function

    Private Shared Function EpisodeMethods(filteredOptions As Structures.ScrapeOptions) As TvEpisodeMethods
        Dim methods = TvEpisodeMethods.ExternalIds
        If filteredOptions.bEpisodeActors OrElse filteredOptions.bEpisodeDirectors OrElse filteredOptions.bEpisodeCredits Then
            methods = methods Or TvEpisodeMethods.Credits
        End If
        Return methods
    End Function

    Private Function RequestTVEpisode(showId As Integer, seasonNumber As Integer, episodeNumber As Integer, methods As TvEpisodeMethods) As TvEpisode
        Dim result = ResolveRequest(Function(token) TVClient.GetTvEpisodeAsync(showId, seasonNumber, episodeNumber, methods, language:=TVLanguage, cancellationToken:=token), String.Format("GetInfo_TVEpisode: tmdbID={0}, Season={1}, Episode={2}, Language={3}", showId, seasonNumber, episodeNumber, TVLanguage))

        If result?.Id Is Nothing Then
            _Logger.Info(String.Format("Can't scrape or episode not found: tmdbID={0}, Season{1}, Episode{2}", showId, seasonNumber, episodeNumber))
            Return Nothing
        End If
        Return result
    End Function

    Private Sub ForgetEpisodeDetail(showId As Integer, seasonNumber As Integer, episodeNumber As Integer)
        Dim client = TVClient
        SyncLock _episodeDetails
            For Each key In _episodeDetails.Keys.Where(Function(entry) ReferenceEquals(entry.Client, client) AndAlso
                    entry.Show = showId AndAlso entry.Season = seasonNumber AndAlso entry.Episode = episodeNumber).ToArray()
                _episodeDetails.Remove(key)
            Next
        End SyncLock
    End Sub

    Private Function ReadSeasonEpisodeDetail(showId As Integer, summary As TvSeasonEpisode, methods As TvEpisodeMethods,
                                             allowReuse As Boolean) As (Detail As TvEpisode, Reused As Boolean)
        ThrowIfCancelled()
        If _episodeCatalogLifetime <= TimeSpan.Zero Then
            Return (RequestTVEpisode(showId, summary.SeasonNumber, summary.EpisodeNumber, methods), False)
        End If

        ' A provider's fresh season response exposes changed episode text, ratings, artwork and other summary fields.
        ' Cache only its corresponding, complete detail response for a short time; independent ID/cast updates still expire.
        Dim signature As String
        Try
            signature = JsonConvert.SerializeObject(summary, Formatting.None)
        Catch ex As JsonException
            Return (RequestTVEpisode(showId, summary.SeasonNumber, summary.EpisodeNumber, methods), False)
        End Try
        Dim key = (TVClient, TVLanguage, showId, summary.SeasonNumber, summary.EpisodeNumber, methods)
        If Not allowReuse Then ForgetEpisodeDetail(showId, summary.SeasonNumber, summary.EpisodeNumber)
        SyncLock _episodeDetails
            Dim cached As (Expires As Long, SeasonSummary As String, Detail As TvEpisode) = Nothing
            If allowReuse AndAlso _episodeDetails.TryGetValue(key, cached) Then
                If cached.Expires > Stopwatch.GetTimestamp() AndAlso String.Equals(cached.SeasonSummary, signature, StringComparison.Ordinal) Then
                    ThrowIfCancelled()
                    Return (cached.Detail, True)
                End If
                _episodeDetails.Remove(key)
            End If
        End SyncLock

        Dim detail = RequestTVEpisode(showId, summary.SeasonNumber, summary.EpisodeNumber, methods)
        ThrowIfCancelled()
        If detail IsNot Nothing AndAlso summary.Id > 0 AndAlso detail.Id = summary.Id AndAlso
            detail.SeasonNumber = summary.SeasonNumber AndAlso detail.EpisodeNumber = summary.EpisodeNumber AndAlso
            detail.ExternalIds IsNot Nothing AndAlso ((methods And TvEpisodeMethods.Credits) = 0 OrElse
            (detail.Credits?.Cast IsNot Nothing AndAlso detail.Credits?.Crew IsNot Nothing)) Then
            SyncLock _episodeDetails
                If _episodeDetails.Count >= MaxCachedEpisodeDetails AndAlso Not _episodeDetails.ContainsKey(key) Then
                    _episodeDetails.Remove(_episodeDetails.OrderBy(Function(entry) entry.Value.Expires).First().Key)
                End If
                Dim expires = Stopwatch.GetTimestamp() + CLng(_episodeCatalogLifetime.TotalSeconds * Stopwatch.Frequency)
                _episodeDetails(key) = (expires, signature, detail)
            End SyncLock
        End If
        Return (detail, False)
    End Function

    Private Function MapTVEpisode(showId As Integer, result As TvEpisode, filteredOptions As Structures.ScrapeOptions,
                                  Optional englishSeasonEpisode As TvSeasonEpisode = Nothing,
                                  Optional captureEvidence As Boolean = False) As MediaContainers.EpisodeDetails
        Dim fallback = EnglishFallback(Function(token) TVEnglishClient.GetTvEpisodeAsync(showId, result.SeasonNumber, result.EpisodeNumber, cancellationToken:=token), "GetTVEpisode (English fallback)")

        Dim nTVEpisode As New MediaContainers.EpisodeDetails With {.Scrapersource = "TMDB"}
        If captureEvidence Then
            nTVEpisode.ScrapedAirDate = result.AirDate?.ToString("yyyy-MM-dd", Globalization.CultureInfo.InvariantCulture)
            nTVEpisode.ScrapedFieldLanguages = New Dictionary(Of String, String)
        End If

        'IDs
        nTVEpisode.UniqueIDs.TMDbId = CInt(Result.Id)
        If Result.ExternalIds IsNot Nothing AndAlso Result.ExternalIds.TvdbId IsNot Nothing Then nTVEpisode.UniqueIDs.TVDbId = CInt(Result.ExternalIds.TvdbId)
        If Result.ExternalIds IsNot Nothing AndAlso Result.ExternalIds.ImdbId IsNot Nothing Then nTVEpisode.UniqueIDs.IMDbId = Result.ExternalIds.ImdbId

        'Episode # Standard
        If Result.EpisodeNumber >= 0 Then
            nTVEpisode.Episode = Result.EpisodeNumber
        End If

        'Season # Standard
        If Result.SeasonNumber >= 0 Then
            nTVEpisode.Season = Result.SeasonNumber
        End If

        'Cast (Actors)
        If filteredOptions.bEpisodeActors Then
            If Result.Credits IsNot Nothing AndAlso Result.Credits.Cast IsNot Nothing Then
                For Each aCast As TMDbLib.Objects.TvShows.Cast In Result.Credits.Cast
                    nTVEpisode.Actors.Add(New MediaContainers.Person With {
                                          .Name = aCast.Name,
                                          .Role = aCast.Character,
                                          .URLOriginal = If(Not String.IsNullOrEmpty(aCast.ProfilePath), String.Concat(TVClient.Config.Images.BaseUrl, "original", aCast.ProfilePath), String.Empty),
                                          .TMDbId = CStr(aCast.Id)})
                Next
            End If
        End If

        'Aired
        If filteredOptions.bEpisodeAired Then
            Dim nDate As Date? = Nothing
            If Result.AirDate.HasValue Then
                nDate = Result.AirDate
            End If
            If nDate.HasValue Then
                'always save date in same date format not depending on users language setting!
                nTVEpisode.Aired = nDate.Value.ToString("yyyy-MM-dd")
            End If
        End If

        'Director / Writer
        If filteredOptions.bEpisodeCredits OrElse filteredOptions.bEpisodeDirectors Then
            If Result.Credits IsNot Nothing AndAlso Result.Credits.Crew IsNot Nothing Then
                For Each aCrew As TMDbLib.Objects.General.Crew In Result.Credits.Crew
                    If filteredOptions.bEpisodeCredits AndAlso aCrew.Department = "Writing" AndAlso (aCrew.Job = "Author" OrElse aCrew.Job = "Screenplay" OrElse aCrew.Job = "Writer") Then
                        nTVEpisode.Credits.Add(aCrew.Name)
                    End If
                    If filteredOptions.bEpisodeDirectors AndAlso aCrew.Department = "Directing" AndAlso aCrew.Job = "Director" Then
                        nTVEpisode.Directors.Add(aCrew.Name)
                    End If
                Next
            End If
        End If

        'Guest Stars
        If filteredOptions.bEpisodeGuestStars Then
            If Result.GuestStars IsNot Nothing Then
                For Each aCast As TMDbLib.Objects.TvShows.Cast In Result.GuestStars
                    nTVEpisode.GuestStars.Add(New MediaContainers.Person With {
                                              .Name = aCast.Name,
                                              .Role = aCast.Character,
                                              .URLOriginal = If(Not String.IsNullOrEmpty(aCast.ProfilePath), String.Concat(TVClient.Config.Images.BaseUrl, "original", aCast.ProfilePath), String.Empty),
                                              .TMDbId = CStr(aCast.Id)
                                              })
                Next
            End If
        End If

        'Plot
        If filteredOptions.bEpisodePlot Then
            Dim plot = If(String.IsNullOrEmpty(result.Overview), englishSeasonEpisode?.Overview, result.Overview)
            If String.IsNullOrEmpty(plot) Then plot = fallback.Value?.Overview
            If Not String.IsNullOrEmpty(plot) Then
                nTVEpisode.Plot = plot
                If captureEvidence Then nTVEpisode.ScrapedFieldLanguages("Plot") =
                    If(String.IsNullOrEmpty(result.Overview), "english-fallback-request", "requested:" & TVLanguage)
            End If
        End If

        'Rating
        'VoteAverage is rounded to get a comparable result as with other reviews 
        If filteredOptions.bEpisodeRating Then
            nTVEpisode.Ratings.Add(New MediaContainers.RatingDetails With {
                                   .Max = 10,
                                   .Type = "themoviedb",
                                   .Value = Math.Round(Result.VoteAverage, 1),
                                   .Votes = Result.VoteCount
                                   })
        End If

        'ThumbPoster
        If Result.StillPath IsNot Nothing Then
            nTVEpisode.ThumbPoster.URLOriginal = String.Concat(TVClient.Config.Images.BaseUrl, "original", Result.StillPath)
            nTVEpisode.ThumbPoster.URLThumb = String.Concat(TVClient.Config.Images.BaseUrl, "w185", Result.StillPath)
        End If

        'Title
        If filteredOptions.bEpisodeTitle Then
            Dim title = If(String.IsNullOrEmpty(result.Name), englishSeasonEpisode?.Name, result.Name)
            If String.IsNullOrEmpty(title) Then title = fallback.Value?.Name
            If Not String.IsNullOrEmpty(title) Then
                nTVEpisode.Title = title
                If captureEvidence Then nTVEpisode.ScrapedFieldLanguages("Title") =
                    If(String.IsNullOrEmpty(result.Name), "english-fallback-request", "requested:" & TVLanguage)
            End If
        End If

        Return nTVEpisode
    End Function

    Public Sub GetInfo_TVSeason(ByRef tvShow As MediaContainers.TVShow, ByVal showId As Integer, ByVal seasonNumber As Integer, ByRef scrapeModifiers As Structures.ScrapeModifiers, ByRef filteredOptions As Structures.ScrapeOptions)
        GetInfo_TVSeason(tvShow, showId, seasonNumber, scrapeModifiers, filteredOptions, Nothing)
    End Sub

    Private Sub GetInfo_TVSeason(tvShow As MediaContainers.TVShow, showId As Integer, seasonNumber As Integer,
                                 scrapeModifiers As Structures.ScrapeModifiers, filteredOptions As Structures.ScrapeOptions,
                                 tryReserveSecondRequest As Func(Of IDisposable))
        Dim fallback = EnglishFallback(Function(token) TVEnglishClient.GetTvSeasonAsync(showId, seasonNumber, cancellationToken:=token), "GetTVSeason (English fallback)")
        Dim methods = If(scrapeModifiers.withSeasons, TMDbLib.Objects.TvShows.TvSeasonMethods.ExternalIds, TMDbLib.Objects.TvShows.TvSeasonMethods.Undefined)
        Dim Result As TMDbLib.Objects.TvShows.TvSeason = ResolveRequest(Function(token) TVClient.GetTvSeasonAsync(showId, seasonNumber, methods, language:=TVLanguage, cancellationToken:=token), String.Format("GetInfo_TVSeason/TVShow: tmdbID={0}, Season={1}, Language={2}", showId, seasonNumber, TVLanguage))

        If Result Is Nothing OrElse Result.Id Is Nothing Then
            _Logger.Info(String.Format("Can't scrape or season not found: ShowID={0}, Season={1}", showId, seasonNumber))
            Return
        End If

        If scrapeModifiers.withSeasons Then
            Dim nTVSeason As New MediaContainers.SeasonDetails With {.Scrapersource = "TMDB"}

            'IDs
            nTVSeason.UniqueIDs.TMDbId = CInt(Result.Id)
            If Result.ExternalIds IsNot Nothing AndAlso Result.ExternalIds.TvdbId IsNot Nothing Then nTVSeason.UniqueIDs.TVDbId = CInt(Result.ExternalIds.TvdbId)

            'Season #
            If Result.SeasonNumber >= 0 Then
                nTVSeason.Season = Result.SeasonNumber
            End If

            'Aired
            If filteredOptions.bSeasonAired Then
                Dim nDate As Date? = Nothing
                If Result.AirDate.HasValue Then
                    nDate = Result.AirDate
                End If
                If nDate.HasValue Then
                    'always save date in same date format not depending on users language setting!
                    nTVSeason.Aired = nDate.Value.ToString("yyyy-MM-dd")
                End If
            End If

            'Plot
            If filteredOptions.bSeasonPlot Then
                If Result.Overview IsNot Nothing AndAlso Not String.IsNullOrEmpty(Result.Overview) Then
                    nTVSeason.Plot = Result.Overview
                ElseIf fallback.Value IsNot Nothing AndAlso fallback.Value.Overview IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Overview) Then
                    nTVSeason.Plot = fallback.Value.Overview
                End If
            End If

            'Title
            If filteredOptions.bSeasonTitle Then
                If Not String.IsNullOrEmpty(Result.Name) Then
                    nTVSeason.Title = Result.Name
                ElseIf fallback.Value IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Name) Then
                    nTVSeason.Title = fallback.Value.Name
                End If
            End If

            tvShow.KnownSeasons.Add(nTVSeason)
        End If

        If scrapeModifiers.withEpisodes AndAlso Result.Episodes IsNot Nothing Then
            AddSeasonEpisodes(tvShow, showId, Result.Episodes, fallback, filteredOptions, tryReserveSecondRequest, Not scrapeModifiers.DoSearch)
        End If

    End Sub

    Private Sub AddSeasonEpisodes(tvShow As MediaContainers.TVShow, showId As Integer, seasonEpisodes As IEnumerable(Of TvSeasonEpisode),
                                  englishSeason As Lazy(Of TvSeason), filteredOptions As Structures.ScrapeOptions,
                                  tryReserveSecondRequest As Func(Of IDisposable), allowReuse As Boolean)
        Dim episodes = seasonEpisodes.Where(Function(episode) episode IsNot Nothing).ToArray()
        Dim details As New List(Of TvEpisode)(episodes.Length)
        Dim methods = EpisodeMethods(filteredOptions)

        ' Season details lack episode external IDs and full cast. Retain detail results,
        ' overlapping at most two requests and preserving season order.
        Dim index As Integer = 0
        Dim reused As Integer = 0
        While index < episodes.Length
            ThrowIfCancelled()
            ' During a provider batch, the current catalog owns one slot. The second
            ' request may run only after the other provider has completed and released a slot.
            Using lease = If(tryReserveSecondRequest Is Nothing OrElse index + 1 >= episodes.Length, Nothing, tryReserveSecondRequest())
                Dim count = If(index + 1 < episodes.Length AndAlso (tryReserveSecondRequest Is Nothing OrElse lease IsNot Nothing), 2, 1)
                Dim resolved As (Detail As TvEpisode, Reused As Boolean)()
                If count = 1 Then
                    resolved = {ReadSeasonEpisodeDetail(showId, episodes(index), methods, allowReuse)}
                Else
                    Dim requests = episodes.Skip(index).Take(count).
                        Select(Function(episode) Task.Run(Function() ReadSeasonEpisodeDetail(showId, episode, methods, allowReuse))).ToArray()
                    resolved = Task.WhenAll(requests).GetAwaiter().GetResult()
                End If
                For Each result In resolved
                    If result.Detail IsNot Nothing Then details.Add(result.Detail)
                    If result.Reused Then reused += 1
                Next
                index += count
            End Using
        End While
        If episodes.Length > 0 Then
            _Logger.Trace("[TMDB_Data] Episode catalog detail resolutions: showID={0}, season={1}; fetched={2}; reused={3}.",
                          showId, episodes(0).SeasonNumber, episodes.Length - reused, reused)
        End If

        Dim needsEnglish As Func(Of TvEpisode, Boolean) =
            Function(episode) (filteredOptions.bEpisodePlot AndAlso String.IsNullOrEmpty(episode.Overview)) OrElse
                              (filteredOptions.bEpisodeTitle AndAlso String.IsNullOrEmpty(episode.Name))
        ' Reuse the season translation already fetched for season metadata, or share one
        ' request across multiple episodes that need English text.
        Dim useEnglishSeason = CanUseEnglishFallback() AndAlso
            (englishSeason.IsValueCreated OrElse details.Where(needsEnglish).Take(2).Count() = 2)
        For Each detail In details
            ThrowIfCancelled()
            Dim englishEpisode As TvSeasonEpisode = Nothing
            If useEnglishSeason AndAlso needsEnglish(detail) Then
                englishEpisode = englishSeason.Value?.Episodes?.FirstOrDefault(
                    Function(episode) episode IsNot Nothing AndAlso Object.Equals(episode.Id, detail.Id) AndAlso
                                      episode.SeasonNumber = detail.SeasonNumber AndAlso episode.EpisodeNumber = detail.EpisodeNumber)
            End If
            tvShow.KnownEpisodes.Add(MapTVEpisode(showId, detail, filteredOptions, englishEpisode))
        Next
    End Sub

    Public Function GetInfo_TVSeason(ByVal showId As Integer, ByVal seasonNumber As Integer, ByRef filteredOptions As Structures.ScrapeOptions) As MediaContainers.SeasonDetails
        Dim fallback = EnglishFallback(Function(token) TVEnglishClient.GetTvSeasonAsync(showId, seasonNumber, cancellationToken:=token), "GetTVSeason (English fallback)")
        Dim Result As TMDbLib.Objects.TvShows.TvSeason = ResolveRequest(Function(token) TVClient.GetTvSeasonAsync(showId, seasonNumber, TMDbLib.Objects.TvShows.TvSeasonMethods.ExternalIds, language:=TVLanguage, cancellationToken:=token), String.Format("GetInfo_TVSeason: tmdbID={0}, Season={1}, Language={2}", showId, seasonNumber, TVLanguage))

        If Result Is Nothing OrElse Result.Id Is Nothing OrElse Result.Id <= 0 OrElse Result.SeasonNumber <> seasonNumber Then
            _Logger.Info(String.Format("Can't scrape or season not found: tmdbID={0}, Season={1}", showId, seasonNumber))
            Return Nothing
        End If

        Dim nTVSeason As New MediaContainers.SeasonDetails With {.Scrapersource = "TMDB",
            .ScrapedParentIds = New MediaContainers.UniqueidContainer(Enums.ContentType.TVShow) With {.TMDbId = showId},
            .ScrapedFieldLanguages = New Dictionary(Of String, String)}

        'IDs
        nTVSeason.UniqueIDs.TMDbId = CInt(Result.Id)
        If Result.ExternalIds IsNot Nothing AndAlso Result.ExternalIds.TvdbId IsNot Nothing Then nTVSeason.UniqueIDs.TVDbId = CInt(Result.ExternalIds.TvdbId)

        'Season #
        If Result.SeasonNumber >= 0 Then
            nTVSeason.Season = Result.SeasonNumber
        End If

        'Aired
        If filteredOptions.bSeasonAired Then
            Dim nDate As Date? = Nothing
            If Result.AirDate.HasValue Then
                nDate = Result.AirDate
            End If
            If nDate.HasValue Then
                'always save date in same date format not depending on users language setting!
                nTVSeason.Aired = nDate.Value.ToString("yyyy-MM-dd")
            End If
        End If

        'Plot
        If filteredOptions.bSeasonPlot Then
            If Result.Overview IsNot Nothing AndAlso Not String.IsNullOrEmpty(Result.Overview) Then
                nTVSeason.Plot = Result.Overview
                nTVSeason.ScrapedFieldLanguages("Plot") = "requested:" & TVLanguage
            ElseIf fallback.Value IsNot Nothing AndAlso fallback.Value.Overview IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Overview) Then
                nTVSeason.Plot = fallback.Value.Overview
                nTVSeason.ScrapedFieldLanguages("Plot") = If(fallback.Value.Id = Result.Id AndAlso fallback.Value.SeasonNumber = seasonNumber,
                    "english-fallback-request", "unverified-fallback")
            End If
        End If

        'Title
        If filteredOptions.bSeasonTitle Then
            If Not String.IsNullOrEmpty(Result.Name) Then
                nTVSeason.Title = Result.Name
                nTVSeason.ScrapedFieldLanguages("Title") = "requested:" & TVLanguage
            ElseIf fallback.Value IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Name) Then
                nTVSeason.Title = fallback.Value.Name
                nTVSeason.ScrapedFieldLanguages("Title") = If(fallback.Value.Id = Result.Id AndAlso fallback.Value.SeasonNumber = seasonNumber,
                    "english-fallback-request", "unverified-fallback")
            End If
        End If

        Return nTVSeason
    End Function

    Friend Function ResolveTVSeasonParent(identity As MediaContainers.UniqueidContainer) As Integer
        Dim show = ResolveRequest(Function(token) TvShowLookup.FindVerifiedAsync(TVClient, -1, TvShowMethods.Undefined, identity, token, TVLanguage),
                                  "Identify parent show for standalone season")
        Return If(show?.Id, -1)
    End Function
    ''' <summary>
    '''  Scrape TV Show details from TMDB
    ''' </summary>
    ''' <param name="showId">TMDB ID of tv show to be scraped</param>
    ''' <param name="getPoster">Scrape posters for the movie?</param>
    ''' <returns>True: success, false: no success</returns>
    Public Function GetInfo_TVShow(ByVal showId As Integer, ByRef scrapeModifiers As Structures.ScrapeModifiers, ByRef filteredOptions As Structures.ScrapeOptions, ByVal getPoster As Boolean) As MediaContainers.TVShow
        Return GetInfo_TVShow(showId, scrapeModifiers, filteredOptions, getPoster, Nothing)
    End Function

    Friend Function GetInfo_TVShow(ByVal showId As Integer, ByRef scrapeModifiers As Structures.ScrapeModifiers, ByRef filteredOptions As Structures.ScrapeOptions,
                                   ByVal getPoster As Boolean, ByVal identity As MediaContainers.UniqueidContainer) As MediaContainers.TVShow
        If showId = -1 Then Return Nothing
        If bwTMDB.CancellationPending Then Return Nothing

        Dim evidence = (Master.eSettings.TVShowScraperMergePreview OrElse Master.eSettings.TVShowScraperApplyVerifiedMerge) AndAlso scrapeModifiers.MainNFO AndAlso
            Not scrapeModifiers.withSeasons AndAlso Not scrapeModifiers.withEpisodes
        Dim methods = ShowMethods(filteredOptions, evidence)
        Dim Result As TMDbLib.Objects.TvShows.TvShow = ResolveRequest(Function(token) TvShowLookup.GetAsync(TVClient, showId, methods, identity, token, TVLanguage), String.Format("GetInfo_TVShow: tmdbID={0}, Language={1}", showId, TVLanguage))

        If Result Is Nothing OrElse Not Result.Id > 0 Then
            _Logger.Warn(String.Format("Can't scrape or tv show not found: [{0}]", showId))
            Return Nothing
        End If

        If Result.Id <> showId Then _Logger.Info("[TMDB_Data] Resolved missing TV ID {0} to {1} using external IDs.", showId, Result.Id)
        Return MapTVShow(Result, scrapeModifiers, filteredOptions, getPoster, evidence)
    End Function

    Private Shared Function ShowMethods(options As Structures.ScrapeOptions, evidence As Boolean) As TvShowMethods
        Dim methods = TvShowMethods.ExternalIds
        If options.bMainActors Then methods = methods Or TvShowMethods.Credits
        If options.bMainCertifications Then methods = methods Or TvShowMethods.ContentRatings
        If evidence AndAlso (options.bMainTitle OrElse options.bMainPlot OrElse options.bMainTagline) Then methods = methods Or TvShowMethods.Translations
        Return methods
    End Function

    Friend Function GetConfirmedTVShow(identity As MediaContainers.UniqueidContainer, options As Structures.ScrapeOptions,
                                       recoverSerial As Boolean) As (Show As MediaContainers.TVShow, Missing As Boolean)
        Return GetConfirmedTVShow(identity, options, recoverSerial, New Structures.ScrapeModifiers With {.MainNFO = True}, Nothing)
    End Function

    Friend Function GetConfirmedTVShow(identity As MediaContainers.UniqueidContainer, options As Structures.ScrapeOptions,
                                       recoverSerial As Boolean, modifiers As Structures.ScrapeModifiers,
                                       tryReserveSecondRequest As Func(Of IDisposable)) As (Show As MediaContainers.TVShow, Missing As Boolean)
        Dim showId = identity.TMDbId
        Dim evidence = (Master.eSettings.TVShowScraperMergePreview OrElse Master.eSettings.TVShowScraperApplyVerifiedMerge) AndAlso
            modifiers.MainNFO AndAlso Not modifiers.withSeasons AndAlso Not modifiers.withEpisodes
        Dim methods = ShowMethods(options, evidence)
        Dim language = TVLanguage
        Dim client = TVClient
        Dim result As TMDbLib.Objects.TvShows.TvShow
        If recoverSerial Then
            result = ResolveRequest(Function(token) TvShowLookup.FindVerifiedAsync(client, showId, methods, identity, token, language), "Recover missing TV show")
            If result IsNot Nothing Then _Logger.Info("[TMDB_Data] Resolved missing TV ID {0} to {1} using external IDs.", showId, result.Id)
        Else
            result = ResolveRequest(Function(token) client.GetTvShowAsync(showId, methods, language:=language, cancellationToken:=token), "Get confirmed TV show")
            If result Is Nothing Then Return (Nothing, Not RequestFailed)
            If result.Id <> showId Then Return (Nothing, False)
        End If
        If result Is Nothing OrElse result.Id <= 0 Then Return (Nothing, False)
        Return (MapTVShow(result, modifiers, options, False, evidence, tryReserveSecondRequest), False)
    End Function

    Private Function MapTVShow(Result As TMDbLib.Objects.TvShows.TvShow, scrapeModifiers As Structures.ScrapeModifiers,
                               filteredOptions As Structures.ScrapeOptions, getPoster As Boolean, evidence As Boolean,
                               Optional tryReserveSecondRequest As Func(Of IDisposable) = Nothing) As MediaContainers.TVShow
        Dim fallbackMethods = If(evidence, TvShowMethods.Translations, TvShowMethods.Undefined)
        Dim fallback = EnglishFallback(Function(token) TVEnglishClient.GetTvShowAsync(Result.Id, fallbackMethods, cancellationToken:=token), "GetTVShow (English fallback)")
        Dim nTVShow As New MediaContainers.TVShow With {.Scrapersource = "TMDB"}

        'IDs
        nTVShow.UniqueIDs.TMDbId = Result.Id
        If Result.ExternalIds IsNot Nothing AndAlso Result.ExternalIds.TvdbId IsNot Nothing AndAlso Integer.TryParse(Result.ExternalIds.TvdbId, 0) Then nTVShow.UniqueIDs.TVDbId = CInt(Result.ExternalIds.TvdbId)
        If Result.ExternalIds IsNot Nothing AndAlso Result.ExternalIds.ImdbId IsNot Nothing Then nTVShow.UniqueIDs.IMDbId = Result.ExternalIds.ImdbId

        If bwTMDB.CancellationPending Or Result Is Nothing Then Return Nothing

        'Actors
        If filteredOptions.bMainActors Then
            If Result.Credits IsNot Nothing AndAlso Result.Credits.Cast IsNot Nothing Then
                For Each aCast As TMDbLib.Objects.TvShows.Cast In Result.Credits.Cast
                    nTVShow.Actors.Add(New MediaContainers.Person With {
                                           .Name = aCast.Name,
                                           .Role = aCast.Character,
                                           .URLOriginal = If(Not String.IsNullOrEmpty(aCast.ProfilePath), String.Concat(TVClient.Config.Images.BaseUrl, "original", aCast.ProfilePath), String.Empty),
                                           .TMDbId = CStr(aCast.Id)
                                           })
                Next
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Certifications
        If filteredOptions.bMainCertifications Then
            If Result.ContentRatings IsNot Nothing AndAlso Result.ContentRatings.Results IsNot Nothing AndAlso Result.ContentRatings.Results.Count > 0 Then
                For Each aCountry In Result.ContentRatings.Results
                    If Not String.IsNullOrEmpty(aCountry.Rating) Then
                        Dim Country = Localization.Countries.Items.FirstOrDefault(Function(l) l.Alpha2 = aCountry.Iso_3166_1)
                        If Country IsNot Nothing AndAlso Country.Name IsNot Nothing AndAlso Not String.IsNullOrEmpty(Country.Name) Then
                            nTVShow.Certifications.Add(String.Concat(Country.Name, ":", aCountry.Rating))
                        Else
                            _Logger.Warn("Unhandled certification country encountered: {0}", aCountry.Iso_3166_1)
                        End If
                    End If
                Next
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Countries 
        If filteredOptions.bMainCountries Then
            If Result.ProductionCountries IsNot Nothing AndAlso Result.ProductionCountries.Count > 0 Then
                For Each aCountry In Result.ProductionCountries
                    nTVShow.Countries.Add(aCountry.Name)
                Next
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Creators
        If filteredOptions.bMainCreators Then
            nTVShow.Creators.AddRange(Result.CreatedBy.Select(Function(f) f.Name))
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Genres
        If filteredOptions.bMainGenres Then
            If If(Result.Genres?.Count, 0) > 0 Then
                nTVShow.Genres.AddRange(Result.Genres.Select(Function(f) f.Name))
            ElseIf fallback.Value IsNot Nothing AndAlso If(fallback.Value.Genres?.Count, 0) > 0 Then
                nTVShow.Genres.AddRange(fallback.Value.Genres.Select(Function(f) f.Name))
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'OriginalLanguage
        nTVShow.OriginalLanguage = GetOriginalLanguage(Result.OriginalLanguage)

        'OriginalTitle
        If filteredOptions.bMainOriginalTitle Then
            nTVShow.OriginalTitle = Result.OriginalName
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Plot
        If filteredOptions.bMainPlot Then
            If Result.Overview IsNot Nothing AndAlso Not String.IsNullOrEmpty(Result.Overview) Then
                nTVShow.Plot = Result.Overview
            ElseIf fallback.Value IsNot Nothing AndAlso fallback.Value.Overview IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Overview) Then
                nTVShow.Plot = fallback.Value.Overview
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Posters (only for SearchResult dialog, auto fallback to "en" by TMDB)
        If getPoster Then
            If Result.PosterPath IsNot Nothing AndAlso Not String.IsNullOrEmpty(Result.PosterPath) Then
                _sPoster = String.Concat(TVClient.Config.Images.BaseUrl, "w92", Result.PosterPath)
            Else
                _sPoster = String.Empty
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Premiered
        If filteredOptions.bMainPremiered Then
            Dim nDate As Date? = Nothing
            If Result.FirstAirDate.HasValue Then
                nDate = Result.FirstAirDate
            ElseIf fallback.Value IsNot Nothing AndAlso fallback.Value.FirstAirDate.HasValue Then
                nDate = fallback.Value.FirstAirDate
            End If
            If nDate.HasValue Then
                'always save date in same date format not depending on users language setting!
                nTVShow.Premiered = nDate.Value.ToString("yyyy-MM-dd")
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Rating
        If filteredOptions.bMainRating Then
            nTVShow.Ratings.Add(New MediaContainers.RatingDetails With {
                                    .Max = 10,
                                    .Type = "themoviedb",
                                    .Value = Result.VoteAverage,
                                    .Votes = Result.VoteCount
                                    })
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Runtime
        If filteredOptions.bMainRuntime Then
            If Result.EpisodeRunTime IsNot Nothing AndAlso Result.EpisodeRunTime.Count > 0 Then
                nTVShow.Runtime = CStr(Result.EpisodeRunTime.Item(0))
            ElseIf fallback.Value IsNot Nothing AndAlso fallback.Value.EpisodeRunTime IsNot Nothing AndAlso fallback.Value.EpisodeRunTime.Count > 0 Then
                nTVShow.Runtime = CStr(fallback.Value.EpisodeRunTime.Item(0))
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Status
        If filteredOptions.bMainStatus Then
            If Not String.IsNullOrEmpty(Result.Status) Then
                nTVShow.Status = Result.Status
            ElseIf fallback.Value IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Status) Then
                nTVShow.Status = fallback.Value.Status
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Studios
        If filteredOptions.bMainStudios Then
            If Result.Networks.Count > 0 Then
                nTVShow.Studios.AddRange(Result.Networks.Select(Function(f) f.Name))
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Tagline
        If filteredOptions.bMainTagline Then
            If Result.Tagline IsNot Nothing AndAlso Not String.IsNullOrEmpty(Result.Tagline) Then
                nTVShow.Tagline = Result.Tagline
            ElseIf fallback.Value IsNot Nothing AndAlso fallback.Value.Tagline IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Tagline) Then
                nTVShow.Tagline = fallback.Value.Tagline
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        'Title
        If filteredOptions.bMainTitle Then
            If Not String.IsNullOrEmpty(Result.Name) Then
                nTVShow.Title = Result.Name
            ElseIf fallback.Value IsNot Nothing AndAlso Not String.IsNullOrEmpty(fallback.Value.Name) Then
                nTVShow.Title = fallback.Value.Name
            End If
        End If

        If bwTMDB.CancellationPending Then Return Nothing

        If evidence Then
            Dim english = If(fallback.IsValueCreated, fallback.Value, Nothing)
            nTVShow.ScrapedFieldLanguages = New Dictionary(Of String, String) From {
                {"Title", ReturnedTVLanguage(If(String.IsNullOrEmpty(Result.Name), english, Result), nTVShow.Title, Function(d) d.Name, True)},
                {"OriginalTitle", If(String.IsNullOrWhiteSpace(Result.OriginalLanguage), "unknown", "original:" & Result.OriginalLanguage)},
                {"Plot", ReturnedTVLanguage(If(String.IsNullOrEmpty(Result.Overview), english, Result), nTVShow.Plot, Function(d) d.Overview)},
                {"Tagline", ReturnedTVLanguage(If(String.IsNullOrEmpty(Result.Tagline), english, Result), nTVShow.Tagline, Function(d) d.Tagline)}
            }
        End If

        'Seasons and Episodes
        If (scrapeModifiers.withEpisodes OrElse scrapeModifiers.withSeasons) AndAlso Result.Seasons IsNot Nothing Then
            For Each aSeason As TMDbLib.Objects.Search.SearchTvSeason In Result.Seasons
                ThrowIfCancelled()
                If aSeason IsNot Nothing Then GetInfo_TVSeason(nTVShow, Result.Id, aSeason.SeasonNumber, scrapeModifiers, filteredOptions, tryReserveSecondRequest)
            Next
        End If
        Return nTVShow
    End Function

    Private Shared Function ReturnedTVLanguage(response As TMDbLib.Objects.TvShows.TvShow, value As String,
                                               read As Func(Of TMDbLib.Objects.General.TranslationData, String),
                                               Optional title As Boolean = False) As String
        Dim translations = response?.Translations?.Translations
        If String.IsNullOrWhiteSpace(value) OrElse translations Is Nothing Then Return "unknown"
        Dim key = If(title, TitleKey(value), value.Trim())
        If title AndAlso (String.IsNullOrWhiteSpace(response.OriginalName) OrElse
            String.Equals(key, TitleKey(response.OriginalName), StringComparison.OrdinalIgnoreCase)) Then Return "unknown"
        Dim matches = translations.Where(Function(entry) entry?.Data IsNot Nothing AndAlso
            Not String.IsNullOrWhiteSpace(entry.Iso_639_1) AndAlso
            If(title, String.Equals(key, TitleKey(read(entry.Data)), StringComparison.OrdinalIgnoreCase),
               String.Equals(key, read(entry.Data)?.Trim(), StringComparison.Ordinal))).ToArray()
        Dim languages = matches.Select(Function(entry) entry.Iso_639_1).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        If languages.Length <> 1 Then Return "unknown"
        Dim regions = matches.Select(Function(entry) If(entry.Iso_3166_1, "")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray()
        Return "returned:" & languages(0).ToLowerInvariant() & If(regions.Length = 1 AndAlso regions(0).Length > 0, "-" & regions(0).ToUpperInvariant(), "")
    End Function

    Public Function GetTMDBbyIMDB(ByVal imdbId As String) As Integer
        Dim result = ResolveRequest(Function(token) TVClient.FindAsync(TMDbLib.Objects.Find.FindExternalSource.Imdb, imdbId, TVLanguage, token), "Find TV show by IMDb ID")
        Return If(If(result?.TvResults?.Count, 0) > 0, result.TvResults(0).Id, -1)
    End Function

    Public Function GetTMDBbyTVDB(ByVal tvdbId As Integer) As Integer
        Dim result = ResolveRequest(Function(token) TVClient.FindAsync(TMDbLib.Objects.Find.FindExternalSource.TvDb, tvdbId.ToString(), TVLanguage, token), "Find TV show by TVDb ID")
        Return If(If(result?.TvResults?.Count, 0) > 0, result.TvResults(0).Id, -1)
    End Function

    Public Function GetMovieStudios(ByVal imdbIdOrTmdbId As String) As List(Of String)
        If String.IsNullOrEmpty(imdbIdOrTmdbId) Then Return New List(Of String)

        Dim alStudio As New List(Of String)
        Dim Movie As TMDbLib.Objects.Movies.Movie = Nothing

        Dim APIResult As Task(Of TMDbLib.Objects.Movies.Movie) = Nothing

        If imdbIdOrTmdbId.ToLower.StartsWith("tt") Then
            APIResult = Task.Run(Function() TimeMovieRequest("GetMovieAsync", Function() _client.GetMovieAsync(imdbIdOrTmdbId)))
        ElseIf Integer.TryParse(imdbIdOrTmdbId, 0) Then
            APIResult = Task.Run(Function() TimeMovieRequest("GetMovieAsync", Function() _client.GetMovieAsync(CInt(imdbIdOrTmdbId))))
        End If

        If APIResult IsNot Nothing AndAlso APIResult.Result IsNot Nothing Then
            Movie = APIResult.Result
        End If

        If Movie IsNot Nothing AndAlso Movie.ProductionCompanies IsNot Nothing AndAlso Movie.ProductionCompanies.Count > 0 Then
            For Each cStudio In Movie.ProductionCompanies
                alStudio.Add(cStudio.Name)
            Next
        End If

        Return alStudio
    End Function

    Public Function GetSearchMovieInfo(ByVal strMovieName As String, ByRef oDBMovie As Database.DBElement, ByVal eType As Enums.ScrapeType, ByVal FilteredOptions As Structures.ScrapeOptions) As MediaContainers.Movie
        Dim r As SearchResults_Movie = SearchMovie(strMovieName, CInt(If(Not String.IsNullOrEmpty(oDBMovie.Movie.Year), oDBMovie.Movie.Year, Nothing)))

        Select Case eType
            Case Enums.ScrapeType.AllAsk, Enums.ScrapeType.FilterAsk, Enums.ScrapeType.MarkedAsk, Enums.ScrapeType.MissingAsk, Enums.ScrapeType.NewAsk, Enums.ScrapeType.SelectedAsk, Enums.ScrapeType.SingleField
                If r.Matches.Count = 1 Then
                    Return GetInfo_Movie(r.Matches.Item(0).UniqueIDs.TMDbId.ToString, FilteredOptions, False)
                Else
                    Using dlgSearch As New dlgTMDBSearchResults_Movie(_addonSettings, Me)
                        If dlgSearch.ShowDialog(r, strMovieName, oDBMovie.Filename) = DialogResult.OK Then
                            If dlgSearch.Result.UniqueIDs.TMDbIdSpecified Then
                                Return GetInfo_Movie(dlgSearch.Result.UniqueIDs.TMDbId.ToString, FilteredOptions, False)
                            End If
                        End If
                    End Using
                End If

            Case Enums.ScrapeType.AllSkip, Enums.ScrapeType.FilterSkip, Enums.ScrapeType.MarkedSkip, Enums.ScrapeType.MissingSkip, Enums.ScrapeType.NewSkip, Enums.ScrapeType.SelectedSkip
                If r.Matches.Count = 1 Then
                    Return GetInfo_Movie(r.Matches.Item(0).UniqueIDs.TMDbId.ToString, FilteredOptions, False)
                End If

            Case Enums.ScrapeType.AllAuto, Enums.ScrapeType.FilterAuto, Enums.ScrapeType.MarkedAuto, Enums.ScrapeType.MissingAuto, Enums.ScrapeType.NewAuto, Enums.ScrapeType.SelectedAuto, Enums.ScrapeType.SingleScrape
                If r.Matches.Count > 0 Then
                    Return GetInfo_Movie(r.Matches.Item(0).UniqueIDs.TMDbId.ToString, FilteredOptions, False)
                End If
        End Select

        Return Nothing
    End Function

    Public Function GetSearchMovieSetInfo(ByVal title As String, ByRef oDBMovieSet As Database.DBElement, ByVal eType As Enums.ScrapeType, ByVal FilteredOptions As Structures.ScrapeOptions) As MediaContainers.Movieset
        Dim r As SearchResults_MovieSet = SearchMovieSet(title)

        Select Case eType
            Case Enums.ScrapeType.AllAsk, Enums.ScrapeType.FilterAsk, Enums.ScrapeType.MarkedAsk, Enums.ScrapeType.MissingAsk, Enums.ScrapeType.NewAsk, Enums.ScrapeType.SelectedAsk, Enums.ScrapeType.SingleField
                If r.Matches.Count = 1 Then
                    Return GetInfo_Movieset(r.Matches.Item(0).UniqueIDs.TMDbId, FilteredOptions, False)
                Else
                    Using dlgSearch As New dlgTMDBSearchResults_MovieSet(_addonSettings, Me)
                        If dlgSearch.ShowDialog(r, title) = DialogResult.OK Then
                            If dlgSearch.Result.UniqueIDs.TMDbIdSpecified Then
                                Return GetInfo_Movieset(dlgSearch.Result.UniqueIDs.TMDbId, FilteredOptions, False)
                            End If
                        End If
                    End Using
                End If

            Case Enums.ScrapeType.AllSkip, Enums.ScrapeType.FilterSkip, Enums.ScrapeType.MarkedSkip, Enums.ScrapeType.MissingSkip, Enums.ScrapeType.NewSkip, Enums.ScrapeType.SelectedSkip
                If r.Matches.Count = 1 Then
                    Return GetInfo_Movieset(r.Matches.Item(0).UniqueIDs.TMDbId, FilteredOptions, False)
                End If

            Case Enums.ScrapeType.AllAuto, Enums.ScrapeType.FilterAuto, Enums.ScrapeType.MarkedAuto, Enums.ScrapeType.MissingAuto, Enums.ScrapeType.NewAuto, Enums.ScrapeType.SelectedAuto, Enums.ScrapeType.SingleScrape
                If r.Matches.Count > 0 Then
                    Return GetInfo_Movieset(r.Matches.Item(0).UniqueIDs.TMDbId, FilteredOptions, False)
                End If
        End Select

        Return Nothing
    End Function

    Public Function GetSearchTVShowInfo(ByVal strShowName As String, ByRef oDBTV As Database.DBElement, ByVal eType As Enums.ScrapeType, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByRef FilteredOptions As Structures.ScrapeOptions) As MediaContainers.TVShow
        Dim r As SearchResults_TVShow = SearchTVShow(strShowName)

        Select Case eType
            Case Enums.ScrapeType.AllAsk, Enums.ScrapeType.FilterAsk, Enums.ScrapeType.MarkedAsk, Enums.ScrapeType.MissingAsk, Enums.ScrapeType.NewAsk, Enums.ScrapeType.SelectedAsk, Enums.ScrapeType.SingleField
                If r.Matches.Count = 1 Then
                    Return GetInfo_TVShow(r.Matches.Item(0).UniqueIDs.TMDbId, ScrapeModifiers, FilteredOptions, False)
                Else
                    Using dlgSearch As New dlgTMDBSearchResults_TV(_addonSettings, Me)
                        If dlgSearch.ShowDialog(r, strShowName, oDBTV.ShowPath) = DialogResult.OK Then
                            If dlgSearch.Result.UniqueIDs.TMDbIdSpecified Then
                                Return GetInfo_TVShow(dlgSearch.Result.UniqueIDs.TMDbId, ScrapeModifiers, FilteredOptions, False)
                            End If
                        End If
                    End Using
                End If

            Case Enums.ScrapeType.AllSkip, Enums.ScrapeType.FilterSkip, Enums.ScrapeType.MarkedSkip, Enums.ScrapeType.MissingSkip, Enums.ScrapeType.NewSkip, Enums.ScrapeType.SelectedSkip
                If r.Matches.Count = 1 Then
                    Return GetInfo_TVShow(r.Matches.Item(0).UniqueIDs.TMDbId, ScrapeModifiers, FilteredOptions, False)
                End If

            Case Enums.ScrapeType.AllAuto, Enums.ScrapeType.FilterAuto, Enums.ScrapeType.MarkedAuto, Enums.ScrapeType.MissingAuto, Enums.ScrapeType.NewAuto, Enums.ScrapeType.SelectedAuto, Enums.ScrapeType.SingleScrape
                If r.Matches.Count > 0 Then
                    Return GetInfo_TVShow(r.Matches.Item(0).UniqueIDs.TMDbId, ScrapeModifiers, FilteredOptions, False)
                End If
        End Select

        Return Nothing
    End Function

    Public Sub GetSearchMovieInfoAsync(ByVal tmdbID As String, ByRef FilteredOptions As Structures.ScrapeOptions)
        '' The rule is that if there is a tt is an IMDB otherwise is a TMDB
        If Not bwTMDB.IsBusy Then
            bwTMDB.WorkerReportsProgress = False
            bwTMDB.WorkerSupportsCancellation = True
            bwTMDB.RunWorkerAsync(New Arguments With {.Search = SearchType.SearchDetails_Movie,
                  .Parameter = tmdbID, .ScrapeOptions = FilteredOptions})
        End If
    End Sub

    Public Sub GetSearchMovieSetInfoAsync(ByVal tmdbColID As String, ByRef FilteredOptions As Structures.ScrapeOptions)
        '' The rule is that if there is a tt is an IMDB otherwise is a TMDB
        If Not bwTMDB.IsBusy Then
            bwTMDB.WorkerReportsProgress = False
            bwTMDB.WorkerSupportsCancellation = True
            bwTMDB.RunWorkerAsync(New Arguments With {.Search = SearchType.SearchDetails_MovieSet,
                  .Parameter = tmdbColID, .ScrapeOptions = FilteredOptions})
        End If
    End Sub

    Public Sub GetSearchTVShowInfoAsync(ByVal tmdbID As String, ByRef FilteredOptions As Structures.ScrapeOptions)
        '' The rule is that if there is a tt is an IMDB otherwise is a TMDB
        If Not bwTMDB.IsBusy Then
            bwTMDB.WorkerReportsProgress = False
            bwTMDB.WorkerSupportsCancellation = True
            bwTMDB.RunWorkerAsync(New Arguments With {.Search = SearchType.SearchDetails_TVShow,
                  .Parameter = tmdbID, .ScrapeOptions = FilteredOptions})
        End If
    End Sub

    Private Async Function TimeMovieRequest(Of T)(ByVal operation As String, ByVal request As Func(Of Task(Of T))) As Task(Of T)
        If Not _Logger.IsTraceEnabled Then Return Await request().ConfigureAwait(False)
        Dim timing = Diagnostics.Stopwatch.StartNew()
        Dim completed As Boolean = False
        Try
            Dim result = Await request().ConfigureAwait(False)
            completed = True
            Return result
        Finally
            _Logger.Trace("[TMDB_Data] Movie request operation={0}; completed={1}; elapsedMs={2}",
                          operation, completed, timing.ElapsedMilliseconds)
        End Try
    End Function

    Public Sub SearchAsync_Movie(ByVal sMovie As String, ByRef filterOptions As Structures.ScrapeOptions, Optional ByVal sYear As String = "")
        '' The rule is that if there is a tt is an IMDB otherwise is a TMDB
        Dim intYear As Integer

        Integer.TryParse(sYear, intYear)

        If Not bwTMDB.IsBusy Then
            bwTMDB.WorkerReportsProgress = False
            bwTMDB.WorkerSupportsCancellation = True
            bwTMDB.RunWorkerAsync(New Arguments With {.Search = SearchType.Movies,
                  .Parameter = sMovie, .ScrapeOptions = filterOptions, .Year = intYear})
        End If
    End Sub

    Public Sub SearchAsync_MovieSet(ByVal sMovieSet As String, ByRef filterOptions As Structures.ScrapeOptions)
        '' The rule is that if there is a tt is an IMDB otherwise is a TMDB
        If Not bwTMDB.IsBusy Then
            bwTMDB.WorkerReportsProgress = False
            bwTMDB.WorkerSupportsCancellation = True
            bwTMDB.RunWorkerAsync(New Arguments With {.Search = SearchType.MovieSets,
                  .Parameter = sMovieSet, .ScrapeOptions = filterOptions})
        End If
    End Sub

    Public Sub SearchAsync_TVShow(ByVal sShow As String, ByRef filterOptions As Structures.ScrapeOptions)

        If Not bwTMDB.IsBusy Then
            bwTMDB.WorkerReportsProgress = False
            bwTMDB.WorkerSupportsCancellation = True
            bwTMDB.RunWorkerAsync(New Arguments With {.Search = SearchType.TVShows,
                  .Parameter = sShow, .ScrapeOptions = filterOptions})
        End If
    End Sub

    Private Function SearchMovie(ByVal strMovie As String, Optional ByVal iYear As Integer = 0) As SearchResults_Movie
        Dim results As New SearchResults_Movie
        If String.IsNullOrEmpty(strMovie) Then Return results

        Dim years = If(iYear > 0 AndAlso _addonSettings.SearchDeviant, {iYear, iYear - 1, iYear + 1}, {iYear})
        For Each year In years
            Dim searchClient = _client
            Dim movies = QueryMovieSearch(searchClient, strMovie, year, 1)
            If movies Is Nothing Then Return results
            If movies.TotalResults = 0 AndAlso CanUseEnglishFallback() Then
                searchClient = _clientE
                movies = QueryMovieSearch(searchClient, strMovie, year, 1)
                If movies Is Nothing Then Return results
            End If
            If movies.TotalResults = 0 Then Continue For

            Dim lastPage = Math.Min(movies.TotalPages, 3)
            For page = 1 To lastPage
                If page > 1 Then
                    movies = QueryMovieSearch(searchClient, strMovie, year, page)
                    If movies Is Nothing Then Exit For
                End If
                If movies.Results Is Nothing Then Continue For
                For Each movie In movies.Results
                    If movie Is Nothing Then Continue For
                    Dim poster As New MediaContainers.Image
                    If movie.PosterPath IsNot Nothing Then
                        poster.URLOriginal = _client.Config.Images.BaseUrl & "original" & movie.PosterPath
                        poster.URLThumb = _client.Config.Images.BaseUrl & "w185" & movie.PosterPath
                    End If
                    results.Matches.Add(New MediaContainers.Movie With {
                        .OriginalTitle = If(movie.OriginalTitle, ""),
                        .Plot = If(movie.Overview, ""),
                        .Title = If(movie.Title, ""),
                        .ThumbPoster = poster,
                        .UniqueIDs = New MediaContainers.UniqueidContainer(Enums.ContentType.Movie) With {.TMDbId = movie.Id},
                        .Year = If(movie.ReleaseDate.HasValue, movie.ReleaseDate.Value.Year.ToString(), "")
                    })
                Next
            Next
            Exit For
        Next

        Return results
    End Function

    Private Function QueryMovieSearch(client As TMDbLib.Client.TMDbClient, title As String, year As Integer,
                                    page As Integer) As TMDbLib.Objects.General.SearchContainer(Of TMDbLib.Objects.Search.SearchMovie)
        Return ResolveRequest(Function(token) client.SearchMovieAsync(title, page, _addonSettings.GetAdultItems, year, cancellationToken:=token), "SearchMovie")
    End Function

    Private Function SearchMovieSet(ByVal strMovieSet As String) As SearchResults_MovieSet
        If String.IsNullOrEmpty(strMovieSet) Then Return New SearchResults_MovieSet

        Dim R As New SearchResults_MovieSet
        Dim Page As Integer = 1
        Dim MovieSets As TMDbLib.Objects.General.SearchContainer(Of TMDbLib.Objects.Search.SearchCollection)
        Dim TotP As Integer
        Dim aE As Boolean

        Dim APIResult As Task(Of TMDbLib.Objects.General.SearchContainer(Of TMDbLib.Objects.Search.SearchCollection))
        APIResult = Task.Run(Function() _client.SearchCollectionAsync(strMovieSet, Page))

        MovieSets = APIResult.Result

        If MovieSets.TotalResults = 0 AndAlso _addonSettings.FallBackEng Then
            APIResult = Task.Run(Function() _clientE.SearchCollectionAsync(strMovieSet, Page))
            MovieSets = APIResult.Result
            aE = True
        End If

        If MovieSets.TotalResults > 0 Then
            Dim strTitle As String = String.Empty
            Dim strPlot As String = String.Empty
            TotP = MovieSets.TotalPages
            While Page <= TotP AndAlso Page <= 3
                If MovieSets.Results IsNot Nothing Then
                    For Each aMovieSet In MovieSets.Results
                        If aMovieSet.Name IsNot Nothing AndAlso Not String.IsNullOrEmpty(aMovieSet.Name) Then
                            strTitle = aMovieSet.Name
                        End If
                        'If aMovieSet.overview IsNot Nothing AndAlso Not String.IsNullOrEmpty(aMovieSet.overview) Then
                        '    strPlot = aMovieSet.overview
                        'End If
                        R.Matches.Add(New MediaContainers.Movieset With {
                                      .Title = strTitle,
                                      .UniqueIDs = New MediaContainers.UniqueidContainer(Enums.ContentType.MovieSet) With {.TMDbId = aMovieSet.Id}
                                      })
                    Next
                End If
                Page = Page + 1
                If aE Then
                    APIResult = Task.Run(Function() _clientE.SearchCollectionAsync(strMovieSet, Page))
                    MovieSets = APIResult.Result
                Else
                    APIResult = Task.Run(Function() _client.SearchCollectionAsync(strMovieSet, Page))
                    MovieSets = APIResult.Result
                End If
            End While
        End If

        Return R
    End Function

    Private Function SearchTVShow(ByVal showName As String) As SearchResults_TVShow
        Dim results As New SearchResults_TVShow
        If String.IsNullOrEmpty(showName) Then Return results

        Dim searchClient = TVClient
        Dim language = TVLanguage
        Dim shows = QueryShowSearch(searchClient, showName, 1, language)
        If shows Is Nothing Then Return results
        If shows.TotalResults = 0 AndAlso CanUseEnglishFallback() Then
            searchClient = TVEnglishClient
            language = "en-US"
            shows = QueryShowSearch(searchClient, showName, 1, language)
            If shows Is Nothing Then Return results
        End If

        Dim lastPage = Math.Min(shows.TotalPages, 3)
        For page = 1 To lastPage
            If page > 1 Then
                shows = QueryShowSearch(searchClient, showName, page, language)
                If shows Is Nothing Then Exit For
            End If
            If shows.Results Is Nothing Then Continue For
            For Each show In shows.Results
                If show Is Nothing Then Continue For
                results.Matches.Add(New MediaContainers.TVShow With {
                    .Premiered = If(show.FirstAirDate.HasValue, show.FirstAirDate.Value.Year.ToString(), ""),
                    .Title = If(String.IsNullOrEmpty(show.Name), If(show.OriginalName, ""), show.Name),
                    .UniqueIDs = New MediaContainers.UniqueidContainer(Enums.ContentType.TVShow) With {.TMDbId = show.Id}
                })
            Next
        Next

        Return results
    End Function

    Private Function QueryShowSearch(client As TMDbLib.Client.TMDbClient, title As String,
                                   page As Integer, language As String) As TMDbLib.Objects.General.SearchContainer(Of TMDbLib.Objects.Search.SearchTv)
        Return ResolveRequest(Function(token) client.SearchTvShowAsync(title, language:=language, page:=page, cancellationToken:=token), "SearchTVShow")
    End Function

#End Region 'Methods

#Region "Nested Types"

    Private Structure Arguments

#Region "Fields"

        Dim FullCast As Boolean
        Dim FullCrew As Boolean
        Dim Parameter As String
        Dim ScrapeModifiers As Structures.ScrapeModifiers
        Dim ScrapeOptions As Structures.ScrapeOptions
        Dim Search As SearchType
        Dim Year As Integer

#End Region 'Fields

    End Structure

    Private Structure Results

#Region "Fields"

        Dim Result As Object
        Dim ResultType As SearchType

#End Region 'Fields

    End Structure

#End Region 'Nested Types

End Class
