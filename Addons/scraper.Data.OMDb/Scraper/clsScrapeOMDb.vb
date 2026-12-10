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
Imports System.Net.Http
Imports System.Text.RegularExpressions
Imports System.Threading
Imports OMDbMovie = MovieCollection.OpenMovieDatabase.Models.Movie

Public Class Scraper

#Region "Fields"

    Shared _Logger As Logger = LogManager.GetCurrentClassLogger()
    Private Shared ReadOnly SharedClient As New HttpClient(New HttpClientHandler With {.AllowAutoRedirect = False})

    Private _addonSettings As OMDb_Data.SpecialSettings
    Private ReadOnly _httpClient As HttpClient
    Private ReadOnly _requestTimeout As TimeSpan

#End Region 'Fields

#Region "Properties"

    Public ReadOnly Property IsClientCreated As Boolean
        Get
            Return Not String.IsNullOrWhiteSpace(_addonSettings?.APIKey)
        End Get
    End Property

#End Region 'Properties

#Region "Methods"

    Public Sub New()
        Me.New(SharedClient, TimeSpan.FromSeconds(8))
    End Sub

    Friend Sub New(httpClient As HttpClient, requestTimeout As TimeSpan)
        _httpClient = httpClient
        _requestTimeout = requestTimeout
    End Sub

    Public Sub CreateAPI(ByVal addonSettings As OMDb_Data.SpecialSettings)
        _addonSettings = addonSettings
    End Sub
    ''' <summary>
    '''  Scrape MovieDetails from OMDb
    ''' </summary>
    ''' <param name="ImdbId">IMDb ID of movie to be scraped</param>
    ''' <returns>True: success, false: no success</returns>
    Public Function GetRatingsByImbId(ByVal ImdbId As String, ByVal contentType As Enums.ContentType, ByVal FilteredOptions As Structures.ScrapeOptions) As MediaContainers.RatingContainer
        Dim fetch = PrepareRatingsFetch(ImdbId, contentType, FilteredOptions, Nothing)
        Return fetch?.Invoke().Ratings
    End Function

    Friend Function PrepareRatingsFetch(imdbId As String, contentType As Enums.ContentType, options As Structures.ScrapeOptions,
                                        cancellationPending As Func(Of Boolean), Optional providerRatingsEnabled As Boolean = True) As Func(Of RatingsResult)
        Dim settings = _addonSettings
        Dim key = settings?.APIKey
        If Not options.bMainRating Then
            LogSkip(contentType, "ratings not requested")
            Return Nothing
        End If
        If Not providerRatingsEnabled OrElse (settings IsNot Nothing AndAlso Not settings.AnyRatingEnabled) Then
            LogSkip(contentType, "no OMDb rating sources selected")
            Return Nothing
        End If
        If String.IsNullOrWhiteSpace(key) Then
            LogSkip(contentType, "API key missing")
            Return Nothing
        End If
        If Not Regex.IsMatch(If(imdbId, String.Empty), "\Att[0-9]{7,}\z", RegexOptions.IgnoreCase Or RegexOptions.CultureInvariant) Then
            LogSkip(contentType, "IMDb ID missing or invalid")
            Return Nothing
        End If
        Dim imdb = settings.IMDb
        Dim metascore = settings.Metascore
        Dim tomatometer = settings.Tomatometer
        Return Function() FetchRatings(key.Trim(), imdbId, contentType, imdb, metascore, tomatometer, cancellationPending)
    End Function

    Friend Shared Sub LogSkip(contentType As Enums.ContentType, reason As String)
        _Logger.Trace("[OMDb_Data] [{0}] Skip: {1}", contentType, reason)
    End Sub

    Friend NotInheritable Class RatingsResult
        Public Property Ratings As MediaContainers.RatingContainer
        Public Property Cancelled As Boolean
        Public Property Failed As Boolean
    End Class

    Private Function FetchRatings(key As String, imdbId As String, contentType As Enums.ContentType,
                                  useIMDb As Boolean, useMetascore As Boolean, useTomatometer As Boolean,
                                  cancellationPending As Func(Of Boolean)) As RatingsResult
        If If(cancellationPending?.Invoke(), False) Then Return New RatingsResult With {.Cancelled = True}
        Dim elapsed = Stopwatch.StartNew()
        Using deadline As New CancellationTokenSource(_requestTimeout)
            Try
                Dim pending = FetchDetailsAsync(key, imdbId, deadline.Token)
                If cancellationPending IsNot Nothing Then
                    While Task.WaitAny({pending}, 50) = -1
                        If cancellationPending() Then deadline.Cancel()
                    End While
                End If
                Dim details = pending.GetAwaiter().GetResult()
                If If(cancellationPending?.Invoke(), False) Then Return New RatingsResult With {.Cancelled = True}
                If details Is Nothing Then
                    LogSkip(contentType, "title absent from OMDb")
                    Return New RatingsResult()
                End If
                Dim ratings = MapRatings(details, contentType, useIMDb, useMetascore, useTomatometer)
                If ratings.Items.Count = 0 Then
                    LogSkip(contentType, "no usable ratings in OMDb response")
                    Return New RatingsResult()
                End If
                Return New RatingsResult With {.Ratings = ratings}
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse
                                        TypeOf ex Is JsonException OrElse TypeOf ex Is IO.IOException
                If If(cancellationPending?.Invoke(), False) Then Return New RatingsResult With {.Cancelled = True}
                Dim reason = If(deadline.IsCancellationRequested, "request deadline exceeded", ex.GetType().Name)
                _Logger.Warn("[OMDb_Data] Ratings retrieval failed: {0}", reason)
                Return New RatingsResult With {.Failed = True}
            Finally
                _Logger.Trace("[OMDb_Data] Ratings request elapsedMs={0}", elapsed.ElapsedMilliseconds)
            End Try
        End Using
    End Function

    Private Async Function FetchDetailsAsync(key As String, imdbId As String, token As CancellationToken) As Task(Of OMDbMovie)
        Dim endpoint = "https://www.omdbapi.com/?i=" & Uri.EscapeDataString(imdbId) & "&apikey=" & Uri.EscapeDataString(key)
        Using response = Await _httpClient.GetAsync(endpoint, token).ConfigureAwait(False)
            response.EnsureSuccessStatusCode()
            Dim json = Await response.Content.ReadAsStringAsync().ConfigureAwait(False)
            Dim details = JsonConvert.DeserializeObject(Of OMDbMovie)(json)
            If details Is Nothing Then Throw New JsonSerializationException("Empty OMDb response.")
            If Not details.IsSuccess Then
                Select Case details.Error?.Trim().ToLowerInvariant()
                    Case "movie not found!", "series not found!", "episode not found!"
                        Return Nothing
                    Case Else
                        Throw New HttpRequestException("OMDb rejected the ratings request.")
                End Select
            End If
            If Not String.Equals(details.ImdbId, imdbId, StringComparison.OrdinalIgnoreCase) Then
                Throw New JsonSerializationException("OMDb returned a different IMDb identity.")
            End If
            Return details
        End Using
    End Function

    Private Shared Function MapRatings(result As OMDbMovie, contentType As Enums.ContentType,
                                       useIMDb As Boolean, useMetascore As Boolean, useTomatometer As Boolean) As MediaContainers.RatingContainer
        Dim nRatings As New MediaContainers.RatingContainer(contentType)

        'Rating
        'IMDb rating
        If useIMDb AndAlso Result.ImdbRating IsNot Nothing AndAlso Result.ImdbVotes IsNot Nothing Then
            Dim dblRating As Double
            Dim iVotes As Integer
            If Double.TryParse(Result.ImdbRating, Globalization.NumberStyles.AllowDecimalPoint, Globalization.CultureInfo.InvariantCulture, dblRating) AndAlso
                dblRating >= 0 AndAlso dblRating <= 10 AndAlso Integer.TryParse(NumUtils.CleanVotes(Result.ImdbVotes), iVotes) Then
                nRatings.Add(New MediaContainers.RatingDetails With {
                             .Max = 10,
                             .Type = "imdb",
                             .Value = dblRating,
                             .Votes = iVotes
                             })
            End If
        End If
        'Metascore
        If useMetascore AndAlso Result.Metascore IsNot Nothing Then
            Dim dblRating As Double
            If Double.TryParse(Result.Metascore, Globalization.NumberStyles.AllowDecimalPoint, Globalization.CultureInfo.InvariantCulture, dblRating) AndAlso
                dblRating >= 0 AndAlso dblRating <= 100 Then
                nRatings.Add(New MediaContainers.RatingDetails With {
                             .Max = 100,
                             .Type = "metacritic",
                             .Value = dblRating
                             })
            End If
        End If
        'Rotten Tomatoes
        If useTomatometer AndAlso result.Ratings IsNot Nothing Then
            For Each rating In result.Ratings
                If Not String.Equals(rating?.Source, "Rotten Tomatoes", StringComparison.OrdinalIgnoreCase) OrElse String.IsNullOrEmpty(rating.Value) Then Continue For
                Dim value As Double
                Dim numericRating = Regex.Match(rating.Value.Trim(), "\A([0-9]+)%\z").Groups(1).Value
                If Double.TryParse(numericRating, Globalization.NumberStyles.AllowDecimalPoint, Globalization.CultureInfo.InvariantCulture, value) AndAlso value <= 100 Then
                    nRatings.Add(New MediaContainers.RatingDetails With {
                                 .Max = 100,
                                 .Type = "tomatometerallcritics",
                                 .Value = value
                                 })
                End If
            Next
        End If
        Return nRatings
    End Function

#End Region 'Methods

End Class
