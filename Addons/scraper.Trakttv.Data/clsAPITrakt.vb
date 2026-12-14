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
Imports TraktNet.Objects.Get.Ratings
Imports TraktNet.Requests.Parameters

Public Class clsAPITrakt

    Private Shared ReadOnly Logger As Logger = LogManager.GetCurrentClassLogger()
    Private ReadOnly _requestTimeout As TimeSpan
    Private ReadOnly _episodeBudget As TimeSpan
    Private ReadOnly _refreshLock As New SemaphoreSlim(1)
    Private _publicClient As TraktClient
    Private _userClient As TraktClient
    Private _authorizing As Integer
    Private _reauthorizationRequired As Boolean

    Public Sub New()
        Me.New(TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(30))
    End Sub

    Friend Sub New(requestTimeout As TimeSpan, episodeBudget As TimeSpan)
        _requestTimeout = requestTimeout
        _episodeBudget = episodeBudget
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
                                             _reauthorizationRequired = False
                                             RaiseEvent NewTokenCreated()
                                             Logger.Trace("Trakt OAuth refresh succeeded for {0} personal ratings.", kind)
                                             Return True
                                         End If
                                         Logger.Warn("Trakt OAuth refresh returned no usable authorization for {0} personal ratings.", kind)
                                         Return False
                                     Catch ex As TraktException When IsInvalidGrant(ex)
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
        Using budget = CancellationTokenSource.CreateLinkedTokenSource(token)
            budget.CancelAfter(_requestTimeout)
            Dim items As New List(Of ITraktRatingsItem)
            Dim page As UInteger = 1
            Do
                Dim response = Await Request(Function(ct) client.Sync.GetRatingsAsync(kind, pagedParameters:=New TraktPagedParameters(page, 100UI),
                                                                                       cancellationToken:=ct), budget.Token).ConfigureAwait(False)
                If response Is Nothing Then Return Nothing
                items.AddRange(response)
                If page >= response.PageCount.GetValueOrDefault(1UI) Then Return items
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
        Dim keys As New List(Of (Kind As TraktSearchIdType, Id As String))
        If kind <> TraktSearchResultType.Movie AndAlso ids.TVDbIdSpecified Then keys.Add((TraktSearchIdType.TvDB, ids.TVDbId.ToString()))
        If ids.IMDbIdSpecified Then keys.Add((TraktSearchIdType.ImDB, ids.IMDbId))
        If ids.TMDbIdSpecified Then keys.Add((TraktSearchIdType.TmDB, ids.TMDbId.ToString()))
        For Each key In keys
            Dim matches = Await Lookup(kind, key.Kind, key.Id, token).ConfigureAwait(False)
            If matches Is Nothing OrElse matches.Count = 0 Then Continue For
            If matches.Count = 1 AndAlso matches.PageCount.GetValueOrDefault(1UI) = 1UI Then Return matches(0)
            ' Keep ambiguous ID matches out of the library.
            Return Nothing
        Next
        Return Nothing
    End Function

    Private Shared Function Rating(value As Double?, votes As Integer?) As MediaContainers.RatingDetails
        If Not value.HasValue OrElse Not votes.HasValue OrElse votes.Value < 0 Then Return Nothing
        Return New MediaContainers.RatingDetails With {.Max = 10, .Type = "trakt", .Value = Math.Round(value.Value, 1), .Votes = votes.Value}
    End Function

    Friend Async Function GetMovie(item As Database.DBElement, options As Structures.ScrapeOptions,
                                   token As CancellationToken) As Task(Of MediaContainers.Movie)
        If _publicClient Is Nothing Then Return Nothing
        Dim match = Await Resolve(TraktSearchResultType.Movie, item.Movie.UniqueIDs, token).ConfigureAwait(False)
        Dim id = If(match?.Movie?.Ids?.Trakt, 0UI)
        If id = 0UI Then Return Nothing
        Dim movie As New MediaContainers.Movie With {.Scrapersource = "Trakt.tv"}
        Dim failed As Exception = Nothing
        If options.bMainRating Then
            Try
                Dim response = Await Request(Function(ct) _publicClient.Movies.GetMovieRatingsAsync(id.ToString(), ct), token).ConfigureAwait(False)
                Dim community = Rating(response?.Value?.Rating, response?.Value?.Votes)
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

    Friend Async Function GetShow(item As Database.DBElement, options As Structures.ScrapeOptions, withEpisodes As Boolean,
                                  token As CancellationToken) As Task(Of MediaContainers.TVShow)
        If _publicClient Is Nothing Then Return Nothing
        Dim match = Await Resolve(TraktSearchResultType.Show, item.TVShow.UniqueIDs, token).ConfigureAwait(False)
        Dim id = If(match?.Show?.Ids?.Trakt, 0UI)
        If id = 0UI Then Return Nothing
        Dim show As New MediaContainers.TVShow With {.Scrapersource = "Trakt.tv"}
        Dim attempt As New PersonalRatingsAttempt
        Dim failed As Exception = Nothing
        If options.bMainRating Then
            Try
                Dim response = Await Request(Function(ct) _publicClient.Shows.GetShowRatingsAsync(id.ToString(), ct), token).ConfigureAwait(False)
                Dim community = Rating(response?.Value?.Rating, response?.Value?.Votes)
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
        If withEpisodes AndAlso (options.bEpisodeRating OrElse wantsPersonalEpisodes) Then
            Dim verified As New List(Of (Details As MediaContainers.EpisodeDetails, Id As UInteger))
            Using traversal = CancellationTokenSource.CreateLinkedTokenSource(token)
                traversal.CancelAfter(_episodeBudget)
                Try
                    For Each episode In item.Episodes
                        traversal.Token.ThrowIfCancellationRequested()
                        Try
                            Dim result = Await GetEpisode(id, episode.TVEpisode, item.Ordering, options.bEpisodeRating, traversal.Token).ConfigureAwait(False)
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
            If publicCount > 0 Then Logger.Trace("Trakt public ratings retrieved for {0} episodes in the show scrape.", publicCount)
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
                                      communityRequested As Boolean, token As CancellationToken) As Task(Of (Details As MediaContainers.EpisodeDetails,
                                                                                                            Id As UInteger, Failure As Exception))
        If local.Season < 0 OrElse local.Episode < 0 Then Return Nothing
        Dim season = CUInt(local.Season)
        Dim number = CUInt(local.Episode)
        Dim mappedId As UInteger = 0UI
        If ordering <> Enums.EpisodeOrdering.Standard Then
            Dim match = Await Resolve(TraktSearchResultType.Episode, local.UniqueIDs, token).ConfigureAwait(False)
            If match?.Episode?.SeasonNumber Is Nothing OrElse match.Episode.Number Is Nothing OrElse
                match.Episode.SeasonNumber.Value < 0 OrElse match.Episode.Number.Value < 0 Then Return Nothing
            Dim mappedShow = If(match.Show?.Ids?.Trakt, 0UI)
            If mappedShow <> 0UI AndAlso mappedShow <> showId Then Return Nothing
            mappedId = If(match.Episode.Ids?.Trakt, 0UI)
            If mappedId = 0UI Then Return Nothing
            season = CUInt(match.Episode.SeasonNumber.Value)
            number = CUInt(match.Episode.Number.Value)
        End If

        Dim route = showId.ToString()
        Dim confirmed As Objects.Get.Episodes.ITraktEpisode
        Try
            Dim extended As TraktExtendedInfo = Nothing
            If communityRequested Then
                extended = New TraktExtendedInfo()
                extended.SetFull()
            End If
            Dim response = Await Request(Function(ct) _publicClient.Episodes.GetEpisodeAsync(route, season, number, extended, ct), token).ConfigureAwait(False)
            confirmed = response?.Value
        Catch ex As TraktException When ex.StatusCode = HttpStatusCode.NotFound
            Return Nothing
        End Try
        Dim id = If(confirmed?.Ids?.Trakt, 0UI)
        If id = 0UI OrElse confirmed.SeasonNumber.GetValueOrDefault(-1) <> season OrElse confirmed.Number.GetValueOrDefault(-1) <> number OrElse
            (mappedId <> 0UI AndAlso id <> mappedId) OrElse Not MatchingEpisodeIds(local.UniqueIDs, confirmed.Ids) Then Return Nothing

        Dim episode As New MediaContainers.EpisodeDetails With {.Scrapersource = "Trakt.tv", .Season = CInt(season), .Episode = CInt(number)}
        If ordering = Enums.EpisodeOrdering.DVD Then
            episode.SeasonDVD = local.Season
            episode.EpisodeDVD = local.Episode
        ElseIf ordering = Enums.EpisodeOrdering.Absolute Then
            episode.EpisodeAbsolute = local.Episode
        End If
        Dim failed As Exception = Nothing
        If communityRequested Then
            Dim community = Rating(confirmed.Rating, confirmed.Votes)
            If community Is Nothing Then
                Try
                    Dim response = Await Request(Function(ct) _publicClient.Episodes.GetEpisodeRatingsAsync(route, season, number, ct), token).ConfigureAwait(False)
                    community = Rating(response?.Value?.Rating, response?.Value?.Votes)
                Catch ex As Exception When Not token.IsCancellationRequested
                    failed = ex
                End Try
            End If
            If community IsNot Nothing Then episode.Ratings.Add(community)
        End If
        If failed IsNot Nothing Then LogFailure("episode community rating", failed)
        Return (episode, id, failed)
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
