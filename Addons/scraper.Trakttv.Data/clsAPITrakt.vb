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
Imports Newtonsoft.Json.Linq
Imports NLog
Imports System.Net
Imports System.Threading
Imports System.Threading.Tasks
Imports TraktNet
Imports TraktNet.Enums
Imports TraktNet.Exceptions
Imports TraktNet.Objects.Authentication
Imports TraktNet.Objects.Basic
Imports TraktNet.Objects.Get.Episodes
Imports TraktNet.Objects.Get.Ratings
Imports TraktNet.Requests.Parameters

Public Class clsAPITrakt

    Private Shared ReadOnly Logger As Logger = LogManager.GetCurrentClassLogger()
    Private ReadOnly _requestTimeout As TimeSpan
    Private ReadOnly _episodeBudget As TimeSpan
    Private ReadOnly _lookups As TraktCache(Of (Kind As TraktSearchResultType, Tvdb As Integer, Imdb As String, Tmdb As Integer), ITraktSearchResult)
    Private ReadOnly _ratings As TraktCache(Of (Kind As TraktSearchResultType, Id As UInteger), (Value As Double, Votes As Integer))
    Private ReadOnly _seasons As TraktCache(Of (Show As UInteger, Season As UInteger), Dictionary(Of UInteger, RatedEpisode))
    Private ReadOnly _episodes As TraktCache(Of (Show As UInteger, Season As UInteger, Number As UInteger), RatedEpisode)
    Private ReadOnly _personalRatings As TraktCache(Of TraktRatingsItemType, (Authorization As ITraktAuthorization, Items As List(Of ITraktRatingsItem)))
    Private ReadOnly _refreshLock As New SemaphoreSlim(1)
    Private _publicClient As TraktClient
    Private _userClient As TraktClient
    Private _authorizing As Integer
    Private _reauthorizationRequired As Boolean

    Public Sub New()
        Me.New(TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(30))
    End Sub

    Friend Sub New(requestTimeout As TimeSpan, episodeBudget As TimeSpan)
        Me.New(requestTimeout, episodeBudget, TimeSpan.FromMinutes(2))
    End Sub

    Friend Sub New(requestTimeout As TimeSpan, episodeBudget As TimeSpan, cacheLifetime As TimeSpan)
        _requestTimeout = requestTimeout
        _episodeBudget = episodeBudget
        _lookups = New TraktCache(Of (TraktSearchResultType, Integer, String, Integer), ITraktSearchResult)(256, cacheLifetime)
        _ratings = New TraktCache(Of (TraktSearchResultType, UInteger), (Double, Integer))(128, cacheLifetime)
        _seasons = New TraktCache(Of (UInteger, UInteger), Dictionary(Of UInteger, RatedEpisode))(32, cacheLifetime)
        _episodes = New TraktCache(Of (UInteger, UInteger, UInteger), RatedEpisode)(256, cacheLifetime)
        _personalRatings = New TraktCache(Of TraktRatingsItemType, (ITraktAuthorization, List(Of ITraktRatingsItem)))(3, cacheLifetime)
    End Sub

    Public Event NewTokenCreated()

    Public ReadOnly Property AccessToken As String
        Get
            Return _userClient.Authorization.AccessToken
        End Get
    End Property

    Public ReadOnly Property Created As Date
        Get
            Return _userClient.Authorization.CreatedAt
        End Get
    End Property

    Public ReadOnly Property ExpiresInSeconds As UInteger
        Get
            Return _userClient.Authorization.ExpiresInSeconds
        End Get
    End Property

    Public ReadOnly Property RefreshToken As String
        Get
            Return _userClient.Authorization.RefreshToken
        End Get
    End Property

    Friend Sub Configure(settings As Addon.AddonSettings, clientId As String, clientSecret As String)
        If _publicClient IsNot Nothing Then Return
        Dim transport As New TraktHttpClientProvider(_requestTimeout)
        ConfigureClients(settings, New TraktClient(clientId, transport), New TraktClient(clientId, clientSecret, transport))
    End Sub

    Friend Sub ConfigureClients(settings As Addon.AddonSettings, publicClient As TraktClient, userClient As TraktClient)
        Dim created As Long
        Dim expires As UInteger
        userClient.Authorization = TraktAuthorization.CreateWith(settings.APIAccessToken, settings.APIRefreshToken)
        If Long.TryParse(settings.APICreated, created) AndAlso created > 0 AndAlso created <= 253402300799L AndAlso
            UInteger.TryParse(settings.APIExpiresInSeconds, expires) AndAlso expires > 0 Then
            Dim createdUtc = DateTimeOffset.FromUnixTimeSeconds(created).UtcDateTime
            If (DateTime.MaxValue - createdUtc).TotalSeconds >= expires Then
                userClient.Authorization = TraktAuthorization.CreateWith(createdUtc, expires, settings.APIAccessToken, settings.APIRefreshToken)
            End If
        End If
        _lookups.Clear()
        _ratings.Clear()
        _seasons.Clear()
        _episodes.Clear()
        _personalRatings.Clear()
        _userClient = userClient
        _publicClient = publicClient
    End Sub

    Friend Sub OfferAuthorization()
        Dim client = _userClient
        If client Is Nothing OrElse (Not _reauthorizationRequired AndAlso
            (client.IsValidForUseWithAuthorization OrElse client.Authorization.IsRefreshPossible)) Then Return
        If Interlocked.CompareExchange(_authorizing, 1, 0) <> 0 Then Return

        ' Device authorization runs separately from metadata and public requests.
        Task.Run(Async Function()
                     Try
                         Dim started = Stopwatch.StartNew()
                         Dim device = (Await Request(Function(token) client.Authentication.GenerateDeviceAsync(token), CancellationToken.None).ConfigureAwait(False))?.Value
                         Dim verification As Uri = Nothing
                         If device Is Nothing OrElse String.IsNullOrWhiteSpace(device.UserCode) OrElse device.IntervalInSeconds = 0 OrElse
                             Not Uri.TryCreate(device.VerificationUrl, UriKind.Absolute, verification) OrElse
                             verification.Scheme <> Uri.UriSchemeHttps OrElse Not verification.IsDefaultPort OrElse
                             verification.Host <> "auth.trakt.tv" Then Return

                         Using dialog As New frmAuthorize
                             If dialog.ShowDeviceCode(verification, device.UserCode) <> DialogResult.OK Then Return
                         End Using

                         Dim remaining = TimeSpan.FromSeconds(device.ExpiresInSeconds) - started.Elapsed
                         If remaining <= TimeSpan.Zero Then Return
                         Using expiry As New CancellationTokenSource(remaining)
                             Dim response = Await client.Authentication.PollForAuthorizationAsync(device, expiry.Token).ConfigureAwait(False)
                             If client Is _userClient AndAlso response?.Value?.IsValid = True Then
                                 _personalRatings.Clear()
                                 _reauthorizationRequired = False
                                 RaiseEvent NewTokenCreated()
                                 Logger.Info("Trakt device authorization succeeded.")
                             End If
                         End Using
                     Catch ex As Exception
                         LogFailure("device authorization", ex)
                     Finally
                         Interlocked.Exchange(_authorizing, 0)
                     End Try
                 End Function)
    End Sub

    Private Async Function Request(Of T)(operation As Func(Of CancellationToken, Task(Of T)), token As CancellationToken) As Task(Of T)
        Using deadline = CancellationTokenSource.CreateLinkedTokenSource(token)
            deadline.CancelAfter(_requestTimeout)
            Try
                deadline.Token.ThrowIfCancellationRequested()
                Dim value = Await operation(deadline.Token).ConfigureAwait(False)
                deadline.Token.ThrowIfCancellationRequested()
                Return value
            Catch ex As OperationCanceledException When Not token.IsCancellationRequested AndAlso deadline.IsCancellationRequested
                Throw New TimeoutException("Trakt request exceeded its deadline.", ex)
            End Try
        End Using
    End Function

    Private Class PersonalRatingsAttempt
        Public RefreshUsed As Boolean
    End Class

    Private Shared Function IsAuthenticationFailure(ex As TraktException) As Boolean
        Return TypeOf ex Is TraktAuthorizationException OrElse ex.StatusCode = HttpStatusCode.Unauthorized
    End Function

    Private Shared Function IsInvalidGrant(ex As TraktException) As Boolean
        If ex.StatusCode <> HttpStatusCode.BadRequest OrElse String.IsNullOrWhiteSpace(ex.Response) Then Return False
        Try
            Dim errorCode = JObject.Parse(ex.Response)("error")
            Return errorCode IsNot Nothing AndAlso errorCode.Type = JTokenType.String AndAlso
                String.Equals(errorCode.Value(Of String)(), "invalid_grant", StringComparison.Ordinal)
        Catch exJson As JsonException
            Return False
        End Try
    End Function

    Private Async Function RefreshOnce(client As TraktClient, previous As ITraktAuthorization,
                                       attempt As PersonalRatingsAttempt, kind As TraktRatingsItemType,
                                       token As CancellationToken) As Task(Of Boolean)
        If attempt.RefreshUsed Then Return False
        attempt.RefreshUsed = True
        Return Await Request(Async Function(refreshToken)
                                 Await _refreshLock.WaitAsync(refreshToken).ConfigureAwait(False)
                                 Try
                                     If client IsNot _userClient Then Return False
                                     If client.Authorization IsNot previous AndAlso client.IsValidForUseWithAuthorization Then Return True
                                     If _reauthorizationRequired Then Return False
                                     If Not client.Authorization.IsRefreshPossible Then
                                         _reauthorizationRequired = True
                                         Logger.Warn("Trakt {0} personal ratings require account authorization.", kind)
                                         Return False
                                     End If
                                     Try
                                         Dim response = Await client.Authentication.RefreshAuthorizationAsync(refreshToken).ConfigureAwait(False)
                                         If response?.Value?.IsValid = True Then
                                             ' A completed exchange consumes the old refresh token even if the scrape is cancelled.
                                             client.Authorization = response.Value
                                             _personalRatings.Clear()
                                             _reauthorizationRequired = False
                                             RaiseEvent NewTokenCreated()
                                             Logger.Trace("Trakt OAuth refresh succeeded for {0} personal ratings.", kind)
                                             Return True
                                         End If
                                         Logger.Warn("Trakt OAuth refresh returned no usable authorization for {0} personal ratings.", kind)
                                         Return False
                                     Catch ex As TraktException When IsInvalidGrant(ex)
                                         _personalRatings.Clear()
                                         _reauthorizationRequired = True
                                         Logger.Warn("Trakt OAuth refresh rejected the saved grant for {0} personal ratings (HTTP 400, invalid_grant). Reauthorize in Trakttv settings.", kind)
                                         Return False
                                     End Try
                                 Finally
                                     _refreshLock.Release()
                                 End Try
                             End Function, token).ConfigureAwait(False)
    End Function

    Private Async Function ReadPersonalRatings(kind As TraktRatingsItemType, attempt As PersonalRatingsAttempt,
                                               token As CancellationToken) As Task(Of List(Of ITraktRatingsItem))
        Dim client = _userClient
        If client Is Nothing OrElse _reauthorizationRequired Then Return Nothing

        Try
            If Not client.IsValidForUseWithAuthorization Then
                If Not Await TryRefreshForRatings(client, client.Authorization, attempt, kind, token).ConfigureAwait(False) Then Return Nothing
            End If

            Dim previous = client.Authorization
            Try
                Return Await ReadPersonalPages(client, kind, token).ConfigureAwait(False)
            Catch ex As TraktException When IsAuthenticationFailure(ex)
                If attempt.RefreshUsed Then
                    If client.Authorization Is previous Then _reauthorizationRequired = True
                    Throw
                End If
            End Try
            If Not Await TryRefreshForRatings(client, previous, attempt, kind, token).ConfigureAwait(False) Then Return Nothing
            previous = client.Authorization
            Try
                Return Await ReadPersonalPages(client, kind, token).ConfigureAwait(False)
            Catch ex As TraktException When IsAuthenticationFailure(ex)
                If client.Authorization Is previous Then _reauthorizationRequired = True
                Throw
            End Try
        Catch ex As Exception When Not token.IsCancellationRequested
            LogFailure(kind.ToString() & " personal ratings read", ex)
            Return Nothing
        End Try
    End Function

    Private Async Function TryRefreshForRatings(client As TraktClient, previous As ITraktAuthorization,
                                                attempt As PersonalRatingsAttempt, kind As TraktRatingsItemType,
                                                token As CancellationToken) As Task(Of Boolean)
        Try
            Return Await RefreshOnce(client, previous, attempt, kind, token).ConfigureAwait(False)
        Catch ex As Exception When Not token.IsCancellationRequested
            LogFailure("OAuth refresh for " & kind.ToString() & " personal ratings", ex)
            Return False
        End Try
    End Function

    Private Async Function ReadPersonalPages(client As TraktClient, kind As TraktRatingsItemType,
                                             token As CancellationToken) As Task(Of List(Of ITraktRatingsItem))
        token.ThrowIfCancellationRequested()
        Dim authorization = client.Authorization
        Dim cached As (Authorization As ITraktAuthorization, Items As List(Of ITraktRatingsItem)) = Nothing
        If _personalRatings.TryGet(kind, cached) AndAlso cached.Authorization Is authorization AndAlso client Is _userClient Then Return cached.Items

        Using budget = CancellationTokenSource.CreateLinkedTokenSource(token)
            budget.CancelAfter(_requestTimeout)
            Dim items As New List(Of ITraktRatingsItem)
            Dim page As UInteger = 1
            Do
                If client IsNot _userClient OrElse client.Authorization IsNot authorization Then Return Nothing
                Dim response = Await Request(Function(ct) client.Sync.GetRatingsAsync(kind, pagedParameters:=New TraktPagedParameters(page, 100UI),
                                                                                       cancellationToken:=ct), budget.Token).ConfigureAwait(False)
                If response Is Nothing OrElse client IsNot _userClient OrElse client.Authorization IsNot authorization Then Return Nothing
                items.AddRange(response)
                If page >= response.PageCount.GetValueOrDefault(1UI) Then
                    budget.Token.ThrowIfCancellationRequested()
                    If items.Count <= 5000 AndAlso items.All(Function(item) item IsNot Nothing) Then _personalRatings.Store(kind, (authorization, items))
                    Return items
                End If
                page += 1UI
            Loop
        End Using
    End Function

    Private Async Function Lookup(kind As TraktSearchResultType, idType As TraktSearchIdType, id As String,
                                  token As CancellationToken) As Task(Of Responses.TraktPagedResponse(Of ITraktSearchResult))
        Try
            Return Await Request(Function(ct) _publicClient.Search.GetIdLookupResultsAsync(idType, id, kind, cancellationToken:=ct), token).ConfigureAwait(False)
        Catch ex As TraktException When ex.StatusCode = HttpStatusCode.NotFound
            Return Nothing
        End Try
    End Function

    Private Async Function Resolve(kind As TraktSearchResultType, ids As MediaContainers.UniqueidContainer,
                                   token As CancellationToken) As Task(Of ITraktSearchResult)
        token.ThrowIfCancellationRequested()
        Dim cacheKey = LookupKey(kind, ids)
        Dim cached As ITraktSearchResult = Nothing
        If _lookups.TryGet(cacheKey, cached) Then Return cached
        Dim keys As New List(Of (Kind As TraktSearchIdType, Id As String))
        If kind <> TraktSearchResultType.Movie AndAlso ids.TVDbIdSpecified Then keys.Add((TraktSearchIdType.TvDB, ids.TVDbId.ToString()))
        If ids.IMDbIdSpecified Then keys.Add((TraktSearchIdType.ImDB, ids.IMDbId))
        If ids.TMDbIdSpecified Then keys.Add((TraktSearchIdType.TmDB, ids.TMDbId.ToString()))
        For Each key In keys
            Dim matches = Await Lookup(kind, key.Kind, key.Id, token).ConfigureAwait(False)
            If matches Is Nothing OrElse matches.Count = 0 Then Continue For
            If matches.Count = 1 AndAlso matches.PageCount.GetValueOrDefault(1UI) = 1UI Then
                Dim match = matches(0)
                If (kind = TraktSearchResultType.Movie AndAlso If(match?.Movie?.Ids?.Trakt, 0UI) > 0UI) OrElse
                    (kind = TraktSearchResultType.Show AndAlso If(match?.Show?.Ids?.Trakt, 0UI) > 0UI) Then
                    _lookups.Store(cacheKey, match)
                End If
                Return match
            End If
            ' Keep ambiguous ID matches out of the library.
            Return Nothing
        Next
        Return Nothing
    End Function

    Private Shared Function LookupKey(kind As TraktSearchResultType, ids As MediaContainers.UniqueidContainer) As (TraktSearchResultType, Integer, String, Integer)
        Return (kind, ids.TVDbId, ids.IMDbId, ids.TMDbId)
    End Function

    Private Shared Function Rating(value As Double?, votes As Integer?) As MediaContainers.RatingDetails
        If Not value.HasValue OrElse Double.IsNaN(value.Value) OrElse value.Value < 0 OrElse value.Value > 10 OrElse
            Not votes.HasValue OrElse votes.Value < 0 Then Return Nothing
        Return New MediaContainers.RatingDetails With {.Max = 10, .Type = "trakt", .Value = Math.Round(value.Value, 1), .Votes = votes.Value}
    End Function

    Private Async Function GetPublicRating(kind As TraktSearchResultType, id As UInteger,
                                          token As CancellationToken) As Task(Of MediaContainers.RatingDetails)
        token.ThrowIfCancellationRequested()
        Dim cached As (Value As Double, Votes As Integer)
        If _ratings.TryGet((kind, id), cached) Then Return Rating(cached.Value, cached.Votes)

        Dim response = If(kind = TraktSearchResultType.Movie,
                          Await Request(Function(ct) _publicClient.Movies.GetMovieRatingsAsync(id.ToString(), ct), token).ConfigureAwait(False),
                          Await Request(Function(ct) _publicClient.Shows.GetShowRatingsAsync(id.ToString(), ct), token).ConfigureAwait(False))
        Dim result = Rating(response?.Value?.Rating, response?.Value?.Votes)
        If result IsNot Nothing Then _ratings.Store((kind, id), (response.Value.Rating.Value, response.Value.Votes.Value))
        Return result
    End Function

    Friend Function GetMovie(item As Database.DBElement, options As Structures.ScrapeOptions,
                             token As CancellationToken) As Task(Of MediaContainers.Movie)
        Return GetMovieByIds(item.Movie.UniqueIDs, options, token)
    End Function

    Friend Async Function GetMovieByIds(ids As MediaContainers.UniqueidContainer, options As Structures.ScrapeOptions,
                                       token As CancellationToken) As Task(Of MediaContainers.Movie)
        If _publicClient Is Nothing Then Return Nothing
        Dim match = Await Resolve(TraktSearchResultType.Movie, ids, token).ConfigureAwait(False)
        Dim id = If(match?.Movie?.Ids?.Trakt, 0UI)
        If id = 0UI Then Return Nothing
        Dim movie As New MediaContainers.Movie With {.Scrapersource = "Trakt.tv"}
        Dim failed As Exception = Nothing
        If options.bMainRating Then
            Try
                Dim community = Await GetPublicRating(TraktSearchResultType.Movie, id, token).ConfigureAwait(False)
                If community IsNot Nothing Then
                    movie.Ratings.Add(community)
                    LogPublicRating("movie", community)
                End If
            Catch ex As Exception When Not token.IsCancellationRequested
                failed = ex
            End Try
        End If
        If options.bMainUserRating Then
            Dim personal = Await ReadPersonalRatings(TraktRatingsItemType.Movie, New PersonalRatingsAttempt, token).ConfigureAwait(False)
            movie.UserRating = If(personal?.FirstOrDefault(Function(entry) If(entry?.Movie?.Ids?.Trakt, 0UI) = id)?.Rating, 0)
        End If
        If failed IsNot Nothing AndAlso Not movie.UserRatingSpecified Then Throw failed
        If failed IsNot Nothing Then LogFailure("movie community rating", failed)
        If Not movie.RatingsSpecified AndAlso Not movie.UserRatingSpecified Then Return Nothing
        Return movie
    End Function

    Friend Function GetShow(item As Database.DBElement, options As Structures.ScrapeOptions, localEpisodes As Database.DBElement(),
                            token As CancellationToken) As Task(Of MediaContainers.TVShow)
        Return GetShowByIds(item.TVShow.UniqueIDs, options, localEpisodes, item.Ordering, token)
    End Function

    Friend Function GetShowPublicRatings(ids As MediaContainers.UniqueidContainer, token As CancellationToken) As Task(Of MediaContainers.TVShow)
        Return GetShowByIds(ids, New Structures.ScrapeOptions With {.bMainRating = True}, Array.Empty(Of Database.DBElement)(), Enums.EpisodeOrdering.Standard, token)
    End Function

    Private Async Function GetShowByIds(ids As MediaContainers.UniqueidContainer, options As Structures.ScrapeOptions,
                                        localEpisodes As Database.DBElement(), ordering As Enums.EpisodeOrdering,
                                        token As CancellationToken) As Task(Of MediaContainers.TVShow)
        If _publicClient Is Nothing Then Return Nothing
        Dim match = Await Resolve(TraktSearchResultType.Show, ids, token).ConfigureAwait(False)
        Dim id = If(match?.Show?.Ids?.Trakt, 0UI)
        If id = 0UI Then Return Nothing
        Dim show As New MediaContainers.TVShow With {.Scrapersource = "Trakt.tv"}
        Dim attempt As New PersonalRatingsAttempt
        Dim failed As Exception = Nothing
        If options.bMainRating Then
            Try
                Dim community = Await GetPublicRating(TraktSearchResultType.Show, id, token).ConfigureAwait(False)
                If community IsNot Nothing Then
                    show.Ratings.Add(community)
                    LogPublicRating("show", community)
                End If
            Catch ex As Exception When Not token.IsCancellationRequested
                failed = ex
            End Try
        End If
        If options.bMainUserRating Then
            Dim personal = Await ReadPersonalRatings(TraktRatingsItemType.Show, attempt, token).ConfigureAwait(False)
            show.UserRating = If(personal?.FirstOrDefault(Function(entry) If(entry?.Show?.Ids?.Trakt, 0UI) = id)?.Rating, 0)
        End If

        Dim wantsPersonalEpisodes = options.bEpisodeUserRating AndAlso _userClient IsNot Nothing AndAlso
            Not _reauthorizationRequired AndAlso (_userClient.IsValidForUseWithAuthorization OrElse _userClient.Authorization.IsRefreshPossible)
        If localEpisodes.Length > 0 AndAlso (options.bEpisodeRating OrElse wantsPersonalEpisodes) Then
            Dim verified As New List(Of (Details As MediaContainers.EpisodeDetails, Id As UInteger))
            Dim catalogs As New Dictionary(Of UInteger, Dictionary(Of UInteger, RatedEpisode))
            Using traversal = CancellationTokenSource.CreateLinkedTokenSource(token)
                traversal.CancelAfter(_episodeBudget)
                Try
                    Dim multiEpisodeSeasons = localEpisodes.Select(Function(entry) entry.TVEpisode).
                        Where(Function(entry) entry.Season >= 0 AndAlso entry.Episode >= 0).
                        GroupBy(Function(episode) episode.Season).
                        Where(Function(group) group.Select(Function(episode) episode.Episode).Distinct().Skip(1).Any()).
                        Select(Function(group) group.Key).ToHashSet()
                    For Each episode In localEpisodes
                        traversal.Token.ThrowIfCancellationRequested()
                        Try
                            Dim batch = options.bEpisodeRating AndAlso (multiEpisodeSeasons.Contains(episode.TVEpisode.Season) OrElse
                                (ordering <> Enums.EpisodeOrdering.Standard AndAlso localEpisodes.Length > 1))
                            Dim result = Await GetEpisode(id, episode.TVEpisode, ordering, options.bEpisodeRating, traversal.Token,
                                                          If(batch, catalogs, Nothing)).ConfigureAwait(False)
                            If result.Details IsNot Nothing Then verified.Add((result.Details, result.Id))
                        Catch ex As Exception When Not traversal.IsCancellationRequested
                            LogFailure("episode rating", ex)
                        End Try
                    Next
                    If wantsPersonalEpisodes AndAlso verified.Count > 0 Then
                        Dim personal = Await ReadPersonalRatings(TraktRatingsItemType.Episode, attempt, traversal.Token).ConfigureAwait(False)
                        For Each episode In verified
                            traversal.Token.ThrowIfCancellationRequested()
                            episode.Details.UserRating = PersonalEpisodeRating(personal, id, episode.Id)
                        Next
                    End If
                Catch ex As OperationCanceledException When Not token.IsCancellationRequested AndAlso traversal.IsCancellationRequested
                    Logger.Warn("Trakt episode traversal exceeded its deadline after {0} verified episodes.", verified.Count)
                End Try
            End Using
            show.KnownEpisodes.AddRange(verified.Select(Function(episode) episode.Details).
                                        Where(Function(details) details.RatingsSpecified OrElse details.UserRatingSpecified))
            Dim publicCount = show.KnownEpisodes.Where(Function(details) details.RatingsSpecified).Count()
            If publicCount > 0 Then Logger.Trace("Trakt public ratings retrieved for {0} local episodes in the show scrape.", publicCount)
        End If
        If failed IsNot Nothing Then
            If Not show.UserRatingSpecified AndAlso show.KnownEpisodes.Count = 0 Then Throw failed
            LogFailure("show community rating", failed)
        End If
        If Not show.RatingsSpecified AndAlso Not show.UserRatingSpecified AndAlso show.KnownEpisodes.Count = 0 Then Return Nothing
        Return show
    End Function

    Friend Async Function GetEpisode(item As Database.DBElement, options As Structures.ScrapeOptions,
                                     token As CancellationToken) As Task(Of MediaContainers.EpisodeDetails)
        If _publicClient Is Nothing OrElse item.Ordering = Enums.EpisodeOrdering.DayOfYear Then Return Nothing
        Dim match = Await Resolve(TraktSearchResultType.Show, item.TVShow.UniqueIDs, token).ConfigureAwait(False)
        Dim id = If(match?.Show?.Ids?.Trakt, 0UI)
        If id = 0UI Then Return Nothing
        Dim result = Await GetEpisode(id, item.TVEpisode, item.Ordering, options.bEpisodeRating, token).ConfigureAwait(False)
        If result.Details Is Nothing Then Return Nothing
        Dim community = result.Details.Ratings.Items.FirstOrDefault()
        If community IsNot Nothing Then LogPublicRating("episode", community)
        If options.bEpisodeUserRating Then
            Dim personal = Await ReadPersonalRatings(TraktRatingsItemType.Episode, New PersonalRatingsAttempt, token).ConfigureAwait(False)
            result.Details.UserRating = PersonalEpisodeRating(personal, id, result.Id)
        End If
        If Not result.Details.UserRatingSpecified AndAlso result.Failure IsNot Nothing Then Throw result.Failure
        If Not result.Details.UserRatingSpecified AndAlso Not result.Details.RatingsSpecified Then Return Nothing
        Return result.Details
    End Function

    Private Shared Sub LogPublicRating(kind As String, rating As MediaContainers.RatingDetails)
        Logger.Trace("Trakt public {0} rating retrieved. Rating={1:0.0}; votes={2}.", kind, rating.Value, rating.Votes)
    End Sub

    Private Async Function GetEpisode(showId As UInteger, local As MediaContainers.EpisodeDetails, ordering As Enums.EpisodeOrdering,
                                      communityRequested As Boolean, token As CancellationToken,
                                      Optional catalogs As Dictionary(Of UInteger, Dictionary(Of UInteger, RatedEpisode)) = Nothing) As Task(Of (Details As MediaContainers.EpisodeDetails,
                                                                                                            Id As UInteger, Failure As Exception))
        token.ThrowIfCancellationRequested()
        If local.Season < 0 OrElse local.Episode < 0 Then Return Nothing
        Dim season = CUInt(local.Season)
        Dim number = CUInt(local.Episode)
        Dim mappedId As UInteger = 0UI
        Dim mapping As ITraktSearchResult = Nothing
        If ordering <> Enums.EpisodeOrdering.Standard Then
            mapping = Await Resolve(TraktSearchResultType.Episode, local.UniqueIDs, token).ConfigureAwait(False)
            If mapping?.Episode?.SeasonNumber Is Nothing OrElse mapping.Episode.Number Is Nothing OrElse
                mapping.Episode.SeasonNumber.Value < 0 OrElse mapping.Episode.Number.Value < 0 Then Return Nothing
            Dim mappedShow = If(mapping.Show?.Ids?.Trakt, 0UI)
            If mappedShow <> 0UI AndAlso mappedShow <> showId Then Return Nothing
            mappedId = If(mapping.Episode.Ids?.Trakt, 0UI)
            If mappedId = 0UI Then Return Nothing
            season = CUInt(mapping.Episode.SeasonNumber.Value)
            number = CUInt(mapping.Episode.Number.Value)
        End If

        Dim confirmed As RatedEpisode = Nothing
        Dim cacheKey = (showId, season, number)
        _episodes.TryGet(cacheKey, confirmed)
        If Not ConfirmsEpisode(confirmed, season, number, mappedId, local.UniqueIDs) Then
            Dim catalog = Await GetSeasonCatalog(showId, season, catalogs, token).ConfigureAwait(False)
            confirmed = Nothing
            If catalog IsNot Nothing Then catalog.TryGetValue(number, confirmed)
        End If
        If Not ConfirmsEpisode(confirmed, season, number, mappedId, local.UniqueIDs) OrElse
            (communityRequested AndAlso Not confirmed.HasRating) Then
            confirmed = Await GetIndividualEpisode(showId, season, number, communityRequested, token).ConfigureAwait(False)
            If Not ConfirmsEpisode(confirmed, season, number, mappedId, local.UniqueIDs) Then Return Nothing
            If confirmed.HasRating Then _episodes.Store(cacheKey, confirmed)
        End If
        If mapping IsNot Nothing Then _lookups.Store(LookupKey(TraktSearchResultType.Episode, local.UniqueIDs), mapping)

        Dim episode As New MediaContainers.EpisodeDetails With {.Scrapersource = "Trakt.tv", .Season = CInt(season), .Episode = CInt(number)}
        If ordering = Enums.EpisodeOrdering.DVD Then
            episode.SeasonDVD = local.Season
            episode.EpisodeDVD = local.Episode
        ElseIf ordering = Enums.EpisodeOrdering.Absolute Then
            episode.EpisodeAbsolute = local.Episode
        End If
        Dim failed As Exception = Nothing
        If communityRequested Then
            Dim community = Rating(confirmed.Value, confirmed.Votes)
            If community Is Nothing Then
                Try
                    Dim response = Await Request(Function(ct) _publicClient.Episodes.GetEpisodeRatingsAsync(showId.ToString(), season, number, ct), token).ConfigureAwait(False)
                    community = Rating(response?.Value?.Rating, response?.Value?.Votes)
                Catch ex As Exception When Not token.IsCancellationRequested
                    failed = ex
                End Try
            End If
            If community IsNot Nothing Then episode.Ratings.Add(community)
        End If
        If failed IsNot Nothing Then LogFailure("episode community rating", failed)
        Return (episode, confirmed.Ids.Trakt, failed)
    End Function

    Private NotInheritable Class RatedEpisode
        Friend ReadOnly Ids As ITraktEpisodeIds
        Friend ReadOnly Season As Integer
        Friend ReadOnly Number As Integer
        Friend ReadOnly Value As Double?
        Friend ReadOnly Votes As Integer?

        Friend Sub New(source As ITraktEpisode)
            Ids = source.Ids
            Season = source.SeasonNumber.GetValueOrDefault(-1)
            Number = source.Number.GetValueOrDefault(-1)
            Value = source.Rating
            Votes = source.Votes
        End Sub

        Friend ReadOnly Property HasRating As Boolean
            Get
                Return Value.HasValue AndAlso Value.Value >= 0 AndAlso Value.Value <= 10 AndAlso Votes.HasValue AndAlso Votes.Value >= 0
            End Get
        End Property
    End Class

    Private Shared Function ConfirmsEpisode(episode As RatedEpisode, season As UInteger, number As UInteger,
                                            mappedId As UInteger, externalIds As MediaContainers.UniqueidContainer) As Boolean
        Dim id = If(episode?.Ids?.Trakt, 0UI)
        Return id > 0UI AndAlso episode.Season = season AndAlso episode.Number = number AndAlso
            (mappedId = 0UI OrElse mappedId = id) AndAlso MatchingEpisodeIds(externalIds, episode.Ids)
    End Function

    Private Shared Function FullEpisodeDetails() As TraktExtendedInfo
        Dim extended As New TraktExtendedInfo
        extended.SetFull()
        Return extended
    End Function

    Private Async Function GetIndividualEpisode(showId As UInteger, season As UInteger, number As UInteger,
                                                communityRequested As Boolean, token As CancellationToken) As Task(Of RatedEpisode)
        Try
            Dim extended = If(communityRequested, FullEpisodeDetails(), Nothing)
            Dim response = Await Request(Function(ct) _publicClient.Episodes.GetEpisodeAsync(showId.ToString(), season, number, extended, ct), token).ConfigureAwait(False)
            If response?.Value IsNot Nothing Then Return New RatedEpisode(response.Value)
        Catch ex As TraktException When ex.StatusCode = HttpStatusCode.NotFound
        End Try
        Return Nothing
    End Function

    Private Async Function GetSeasonCatalog(showId As UInteger, season As UInteger,
                                            catalogs As Dictionary(Of UInteger, Dictionary(Of UInteger, RatedEpisode)),
                                            token As CancellationToken) As Task(Of Dictionary(Of UInteger, RatedEpisode))
        Dim result As Dictionary(Of UInteger, RatedEpisode) = Nothing
        If _seasons.TryGet((showId, season), result) Then Return result
        If catalogs Is Nothing OrElse catalogs.TryGetValue(season, result) Then Return result

        ' Try an incomplete or failed season once per scrape. Individual requests cover missing episodes.
        catalogs(season) = Nothing
        Try
            Dim response = Await Request(Function(ct) _publicClient.Seasons.GetSeasonAsync(showId.ToString(), season, FullEpisodeDetails(),
                                                                                          cancellationToken:=ct), token).ConfigureAwait(False)
            If response Is Nothing OrElse response.Count = 0 Then Return Nothing
            result = response.Where(Function(item) item IsNot Nothing).
                Select(Function(item) New RatedEpisode(item)).
                Where(Function(item) item.Season = season AndAlso item.Number >= 0).
                GroupBy(Function(item) item.Number).Where(Function(group) group.Count() = 1).
                Select(Function(group) group.First()).Where(Function(item) If(item.Ids?.Trakt, 0UI) > 0UI).
                ToDictionary(Function(item) CUInt(item.Number))
            token.ThrowIfCancellationRequested()
            catalogs(season) = result
            If result.Count = response.Count AndAlso result.Count <= 500 AndAlso result.Values.All(Function(item) item.HasRating) Then
                _seasons.Store((showId, season), result)
            End If
        Catch ex As Exception When Not token.IsCancellationRequested
            LogFailure("season ratings", ex)
        End Try
        Return result
    End Function

    Private Shared Function PersonalEpisodeRating(personal As List(Of ITraktRatingsItem), showId As UInteger, episodeId As UInteger) As Integer
        Return If(personal?.FirstOrDefault(Function(entry) If(entry?.Show?.Ids?.Trakt, 0UI) = showId AndAlso
                                              If(entry?.Episode?.Ids?.Trakt, 0UI) = episodeId)?.Rating, 0)
    End Function

    Private Shared Function MatchingEpisodeIds(local As MediaContainers.UniqueidContainer, remote As Objects.Get.Episodes.ITraktEpisodeIds) As Boolean
        Dim tvdb = local.TVDbIdSpecified AndAlso remote.Tvdb.GetValueOrDefault() > 0UI
        Dim imdb = local.IMDbIdSpecified AndAlso Not String.IsNullOrEmpty(remote.Imdb)
        Dim tmdb = local.TMDbIdSpecified AndAlso remote.Tmdb.GetValueOrDefault() > 0UI
        If tvdb AndAlso local.TVDbId <> remote.Tvdb.Value Then Return False
        If imdb AndAlso Not String.Equals(local.IMDbId, remote.Imdb, StringComparison.OrdinalIgnoreCase) Then Return False
        If tmdb AndAlso local.TMDbId <> remote.Tmdb.Value Then Return False
        Return tvdb OrElse imdb OrElse tmdb OrElse Not (local.TVDbIdSpecified OrElse local.IMDbIdSpecified OrElse local.TMDbIdSpecified)
    End Function

    Friend Shared Sub LogFailure(operation As String, ex As Exception)
        Dim failure = TryCast(ex, TraktException)
        If failure IsNot Nothing AndAlso CInt(failure.StatusCode) > 0 Then
            Logger.Warn("Trakt {0} failed (HTTP {1}).", operation, CInt(failure.StatusCode))
        Else
            Logger.Warn("Trakt {0} failed ({1}).", operation, ex.GetType().Name)
        End If
    End Sub

End Class
