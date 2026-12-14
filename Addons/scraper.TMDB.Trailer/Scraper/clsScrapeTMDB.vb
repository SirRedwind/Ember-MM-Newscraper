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

Imports System.Threading
Imports EmberAPI
Imports NLog
Imports TMDbLib.Client
Imports TMDbLib.Objects.Movies

Public Class clsAPITMDB
    Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()
    Private ReadOnly _clientLock As New Object
    Private ReadOnly _createClient As Func(Of String, TMDbClient)
    Private ReadOnly _requestTimeout As TimeSpan
    Private _client As TMDbClient
    Private _clientKey As String

    Public Sub New()
        Me.New(Function(key) New TMDbClient(key) With {.MaxRetryCount = 2}, TimeSpan.FromSeconds(8))
    End Sub

    Friend Sub New(createClient As Func(Of String, TMDbClient), requestTimeout As TimeSpan)
        _createClient = createClient
        _requestTimeout = requestTimeout
    End Sub

    Private Function GetClient(apiKey As String) As TMDbClient
        SyncLock _clientLock
            If _client Is Nothing OrElse Not String.Equals(_clientKey, apiKey, StringComparison.Ordinal) Then
                _client = _createClient(apiKey)
                _clientKey = apiKey
            End If
            Return _client
        End SyncLock
    End Function

    Public Function GetTrailers(ByRef tmdbId As Integer, imdbId As String, language As String,
                                settings As TMDB_Trailer.AddonSettings, cancellationPending As Func(Of Boolean)) As List(Of MediaContainers.MediaFile)
        Dim trailers As New List(Of MediaContainers.MediaFile)
        Dim catalog = GetCatalog(tmdbId, imdbId, language, settings, cancellationPending)
        If catalog Is Nothing Then Return trailers

        For Each video In catalog
            ThrowIfCancelled(cancellationPending)
            If video.Site <> "YouTube" OrElse String.IsNullOrEmpty(video.Key) Then Continue For
            Dim trailer = YouTube.Scraper.GetVideoDetails(video.Key)
            ThrowIfCancelled(cancellationPending)
            If trailer IsNot Nothing Then
                trailer.LongLanguage = If(String.IsNullOrEmpty(video.Language), String.Empty, Localization.Languages.Get_Name_By_Alpha2(video.Language))
                trailer.Scraper = "TMDb"
                trailer.Language = If(video.Language, String.Empty)
                trailer.VideoType = GetVideoType(video.Type)
                trailers.Add(trailer)
            End If
        Next
        Return trailers
    End Function

    Friend Function GetCatalog(ByRef tmdbId As Integer, imdbId As String, language As String,
                               settings As TMDB_Trailer.AddonSettings,
                               cancellationPending As Func(Of Boolean)) As IReadOnlyList(Of TMDbTrailerCatalog.Video)
        ThrowIfCancelled(cancellationPending)
        If (tmdbId <= 0 AndAlso String.IsNullOrEmpty(imdbId)) OrElse String.IsNullOrWhiteSpace(settings.APIKey) Then Return Nothing

        Dim elapsed = Stopwatch.StartNew()
        Dim requestCount As Integer
        Dim catalog As IReadOnlyList(Of TMDbTrailerCatalog.Video) = Nothing
        Dim preferredLanguage = If(String.IsNullOrEmpty(language), TMDbTrailerCatalog.DefaultLanguage, language)
        Try
            catalog = ReadCatalog(tmdbId, imdbId, preferredLanguage, settings.APIKey, cancellationPending, requestCount)
            If If(catalog?.Count, 0) = 0 AndAlso settings.FallBackEng AndAlso
                Not String.Equals(preferredLanguage, TMDbTrailerCatalog.DefaultLanguage, StringComparison.OrdinalIgnoreCase) Then
                catalog = ReadCatalog(tmdbId, imdbId, TMDbTrailerCatalog.DefaultLanguage, settings.APIKey, cancellationPending, requestCount)
            End If
            ThrowIfCancelled(cancellationPending)
            Return catalog
        Finally
            logger.Trace("[TMDB_Trailer] Catalog movieId={0}; requests={1}; candidates={2}; elapsedMs={3}",
                         tmdbId, requestCount, If(catalog?.Count, 0), elapsed.ElapsedMilliseconds)
        End Try
    End Function

    Private Function ReadCatalog(ByRef tmdbId As Integer, imdbId As String, language As String, apiKey As String,
                                 cancellationPending As Func(Of Boolean), ByRef requestCount As Integer) As IReadOnlyList(Of TMDbTrailerCatalog.Video)
        ThrowIfCancelled(cancellationPending)
        Dim cached = TMDbTrailerCatalog.Read(apiKey, tmdbId, language)
        If cached IsNot Nothing Then Return cached

        Dim requestedId = tmdbId
        Dim result As Movie
        Using deadline As New CancellationTokenSource(_requestTimeout)
            Dim token = deadline.Token
            Try
                Dim client = GetClient(apiKey)
                requestCount += 1
                ' Keep the same appended response and language semantics as the metadata request.
                Dim pending = Task.Run(Function() If(requestedId > 0,
                    client.GetMovieAsync(requestedId, language, Nothing, MovieMethods.Videos, token),
                    client.GetMovieAsync(imdbId, language, Nothing, MovieMethods.Videos, token)), token)
                While Task.WaitAny({pending}, 50, token) = -1
                    If If(cancellationPending?.Invoke(), False) Then deadline.Cancel()
                End While
                ThrowIfCancelled(cancellationPending)
                token.ThrowIfCancellationRequested()
                result = pending.GetAwaiter().GetResult()
            Catch ex As Exception
                ThrowIfCancelled(cancellationPending)
                Dim reason = If(deadline.IsCancellationRequested, "request deadline exceeded", ex.GetBaseException().GetType().Name)
                logger.Warn("[TMDB_Trailer] Video catalog request failed: {0}", reason)
                Return Nothing
            End Try
        End Using

        If result Is Nothing OrElse result.Id <= 0 OrElse (requestedId > 0 AndAlso result.Id <> requestedId) Then Return Nothing
        tmdbId = result.Id
        Dim videos = result.Videos?.Results
        If videos Is Nothing OrElse videos.Any(Function(video) video Is Nothing) Then Return Nothing
        ThrowIfCancelled(cancellationPending)
        Return TMDbTrailerCatalog.Store(apiKey, tmdbId, language,
            videos.Select(Function(video) New TMDbTrailerCatalog.Video(video.Site, video.Key, video.Iso_639_1, video.Type)))
    End Function

    Private Shared Sub ThrowIfCancelled(cancellationPending As Func(Of Boolean))
        If If(cancellationPending?.Invoke(), False) Then Throw New OperationCanceledException()
    End Sub

    Private Shared Function GetVideoType(type As String) As Enums.VideoType
        Select Case If(type, String.Empty).ToLowerInvariant()
            Case "clip"
                Return Enums.VideoType.Clip
            Case "featurette"
                Return Enums.VideoType.Featurette
            Case "teaser"
                Return Enums.VideoType.Teaser
            Case "trailer"
                Return Enums.VideoType.Trailer
            Case Else
                Return Enums.VideoType.Any
        End Select
    End Function
End Class
