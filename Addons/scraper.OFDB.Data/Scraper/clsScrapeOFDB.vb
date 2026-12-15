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
Imports System.Net
Imports System.Net.Http
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports EmberAPI
Imports HtmlAgilityPack
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq
Imports NLog

Namespace OFDB
    Public Class Scraper
        Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()
        Private Shared ReadOnly defaultClient As HttpClient = CreateClient(Nothing)

        Private ReadOnly _baseUri As Uri
        Private ReadOnly _budget As TimeSpan

        Public Sub New()
            Me.New(New Uri("https://www.ofdb.de/"), TimeSpan.FromSeconds(8))
        End Sub

        Friend Sub New(baseUri As Uri, budget As TimeSpan)
            _baseUri = baseUri
            _budget = budget
        End Sub

        Public Function FetchMovie(imdbId As String, options As Structures.ScrapeOptions, language As String,
                                   cancellationPending As Func(Of Boolean)) As Interfaces.ModuleResult_Data_Movie
            Return FetchMovie(imdbId, options, language, CaptureProxy(), cancellationPending)
        End Function

        Friend Function FetchMovie(imdbId As String, options As Structures.ScrapeOptions, language As String,
                                   proxy As IWebProxy, cancellationPending As Func(Of Boolean)) As Interfaces.ModuleResult_Data_Movie
            If IsCancelled(cancellationPending) Then Return New Interfaces.ModuleResult_Data_Movie With {.Cancelled = True}
            Dim localized = If(language, String.Empty).StartsWith("de", StringComparison.OrdinalIgnoreCase)
            If String.IsNullOrEmpty(imdbId) OrElse Not Regex.IsMatch(imdbId, "\Att[0-9]{7,}\z") OrElse
                Not (options.bMainOriginalTitle OrElse options.bMainGenres OrElse options.bMainCertifications OrElse
                    (localized AndAlso (options.bMainTitle OrElse options.bMainPlot))) Then Return New Interfaces.ModuleResult_Data_Movie()

            Dim movie As MediaContainers.Movie = Nothing
            Dim phase = "IMDb lookup"
            Dim failed As Boolean = False
            Using deadline As New CancellationTokenSource(_budget)
                Try
                    CheckCancellation(deadline, cancellationPending)
                    Using proxyClient = If(proxy Is Nothing, Nothing, CreateClient(proxy))
                        Dim client = If(proxyClient, defaultClient)
                        Dim search = Download(client, New Uri(_baseUri, "quicksearch.php?term=" & imdbId), phase, deadline, cancellationPending)
                        Dim matches = JArray.Parse(search).OfType(Of JObject)().
                            Where(Function(item) String.Equals(CStr(item("category")), "Titel", StringComparison.Ordinal)).ToList()
                        If matches.Count = 0 Then Return New Interfaces.ModuleResult_Data_Movie()
                        Dim links = matches.
                            Select(Function(item) SiteLink(CStr(item("url")), "\A/film/[0-9]+,[^/]+/\z")).
                            Where(Function(link) link IsNot Nothing).Distinct().ToList()
                        If links.Count <> 1 Then Throw New InvalidDataException("IMDb lookup did not return one unambiguous film link")

                        phase = "film details"
                        Dim film = ParseHtml(Download(client, links(0), phase, deadline, cancellationPending))
                        movie = ParseMovie(film, imdbId, options, localized)

                        If localized AndAlso options.bMainPlot Then
                            Dim description = film.DocumentNode.SelectSingleNode("//*[@itemprop='description']")
                            If description IsNot Nothing Then
                                Dim filmId = Regex.Match(links(0).AbsolutePath, "\A/film/([0-9]+),").Groups(1).Value
                                Dim plotLink = description.ParentNode.SelectNodes("./a[@href]")?.Select(
                                    Function(link) SiteLink(link.GetAttributeValue("href", ""), "\A/film/" & filmId & ",[0-9]+,[^/]+/plot/\z")).
                                    FirstOrDefault(Function(link) link IsNot Nothing)
                                If plotLink IsNot Nothing Then
                                    phase = "full plot"
                                    movie.Plot = ParsePlot(ParseHtml(Download(client, plotLink, phase, deadline, cancellationPending)))
                                    If Not movie.PlotSpecified Then Throw New InvalidDataException("Full plot markup was missing")
                                ElseIf Not Regex.IsMatch(NodeText(description), "(?:…|\.{3})\s*\z") Then
                                    movie.Plot = NodeText(description)
                                End If
                            End If
                        End If
                    End Using
                Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse
                                           TypeOf ex Is IOException OrElse TypeOf ex Is InvalidDataException OrElse TypeOf ex Is JsonException
                    If IsCancelled(cancellationPending) Then Return New Interfaces.ModuleResult_Data_Movie With {.Cancelled = True}
                    failed = True
                    Dim cause = ex.GetBaseException()
                    Dim reason = If(deadline.IsCancellationRequested, "time budget exceeded", cause.GetType().Name & ": " & cause.Message)
                    logger.Warn("[OFDB_Data] {0} failed: {1}", phase, reason)
                End Try
            End Using

            If IsCancelled(cancellationPending) Then Return New Interfaces.ModuleResult_Data_Movie With {.Cancelled = True}
            If movie IsNot Nothing AndAlso (movie.TitleSpecified OrElse movie.OriginalTitleSpecified OrElse movie.PlotSpecified OrElse
                movie.GenresSpecified OrElse movie.CertificationsSpecified) Then
                Return New Interfaces.ModuleResult_Data_Movie With {.Result = movie}
            End If
            Return New Interfaces.ModuleResult_Data_Movie With {.RetrievalFailed = failed}
        End Function

        Private Shared Function CreateClient(proxy As IWebProxy) As HttpClient
            Dim handler As New HttpClientHandler With {
                .AutomaticDecompression = DecompressionMethods.GZip Or DecompressionMethods.Deflate,
                .MaxAutomaticRedirections = 3
            }
            If proxy IsNot Nothing Then handler.Proxy = proxy
            Return New HttpClient(handler) With {.Timeout = Timeout.InfiniteTimeSpan}
        End Function

        Friend Shared Function CaptureProxy() As IWebProxy
            Dim settings = Master.eSettings
            Dim address = settings.ProxyURI
            Dim port = settings.ProxyPort
            If String.IsNullOrEmpty(address) OrElse port < 0 Then Return Nothing
            Dim proxy As New WebProxy(address, port) With {.BypassProxyOnLocal = True}
            Dim credentials = settings.ProxyCredentials
            If credentials IsNot Nothing AndAlso Not String.IsNullOrEmpty(credentials.UserName) AndAlso Not String.IsNullOrEmpty(credentials.Password) Then
                proxy.Credentials = New NetworkCredential(credentials.UserName, credentials.Password, credentials.Domain)
            Else
                proxy.Credentials = CredentialCache.DefaultCredentials
            End If
            Return proxy
        End Function

        Private Shared Function IsCancelled(cancellationPending As Func(Of Boolean)) As Boolean
            Return cancellationPending IsNot Nothing AndAlso cancellationPending()
        End Function

        Private Shared Sub CheckCancellation(deadline As CancellationTokenSource, cancellationPending As Func(Of Boolean))
            If IsCancelled(cancellationPending) Then deadline.Cancel()
            deadline.Token.ThrowIfCancellationRequested()
        End Sub

        Private Function Download(client As HttpClient, url As Uri, phase As String, deadline As CancellationTokenSource,
                                  cancellationPending As Func(Of Boolean)) As String
            CheckCancellation(deadline, cancellationPending)
            Dim elapsed = Stopwatch.StartNew()
            Try
                Dim pending = client.GetAsync(url, HttpCompletionOption.ResponseContentRead, deadline.Token)
                While cancellationPending IsNot Nothing AndAlso Task.WaitAny({pending}, 50) = -1
                    If IsCancelled(cancellationPending) Then deadline.Cancel()
                End While
                Using response = pending.GetAwaiter().GetResult()
                    CheckCancellation(deadline, cancellationPending)
                    response.EnsureSuccessStatusCode()
                    If Not SameOrigin(response.RequestMessage.RequestUri) Then Throw New InvalidDataException("Unexpected redirect origin")
                    Dim body = response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
                    If String.IsNullOrWhiteSpace(body) Then Throw New InvalidDataException("Empty response")
                    Return body
                End Using
            Finally
                logger.Trace("[OFDB_Data] {0} request elapsed={1} ms", phase, elapsed.ElapsedMilliseconds)
            End Try
        End Function

        Private Function SameOrigin(link As Uri) As Boolean
            Return link.Scheme = _baseUri.Scheme AndAlso link.Host = _baseUri.Host AndAlso link.Port = _baseUri.Port AndAlso
                String.IsNullOrEmpty(link.UserInfo)
        End Function

        Private Function SiteLink(value As String, pathPattern As String) As Uri
            Dim link As Uri = Nothing
            If String.IsNullOrEmpty(value) OrElse Not Uri.TryCreate(_baseUri, HttpUtility.HtmlDecode(value), link) OrElse
                Not SameOrigin(link) OrElse Not Regex.IsMatch(link.AbsolutePath, pathPattern) Then Return Nothing
            Return link
        End Function

        Private Shared Function ParseHtml(body As String) As HtmlDocument
            Dim document As New HtmlDocument
            document.LoadHtml(body)
            Return document
        End Function

        Private Shared Function ParseMovie(film As HtmlDocument, imdbId As String, options As Structures.ScrapeOptions, localized As Boolean) As MediaContainers.Movie
            Dim details = film.DocumentNode.SelectSingleNode("//*[@id='div_Details']")
            Dim imdbLink = details?.SelectSingleNode(".//h5//a[@href]")
            Dim identity = If(imdbLink?.GetAttributeValue("href", ""), "")
            If Not Regex.IsMatch(identity, "\Ahttps?://(?:www\.)?imdb\.com/title/" & imdbId & "(?:[/?#]|\z)", RegexOptions.IgnoreCase) Then
                Throw New InvalidDataException("Film page did not confirm the IMDb ID")
            End If

            Dim movie As New MediaContainers.Movie With {.Scrapersource = "OFDB"}
            If localized AndAlso options.bMainTitle Then
                movie.Title = Regex.Replace(NodeText(film.DocumentNode.SelectSingleNode("//h1[@itemprop='name']")), "\s+\([0-9]{4}\)\z", "")
            End If
            If options.bMainOriginalTitle Then movie.OriginalTitle = DetailValue(details, "Originaltitel:")
            If options.bMainGenres Then
                Dim genres = details.SelectNodes(".//*[@itemprop='genre']")
                If genres IsNot Nothing Then
                    movie.Genres.AddRange(genres.Select(AddressOf NodeText).Where(Function(genre) genre.Length > 0).
                                          Distinct(StringComparer.OrdinalIgnoreCase))
                End If
            End If
            If options.bMainCertifications Then
                ' Shop and release ratings apply to individual editions.
                Dim rating = Regex.Match(DetailValue(details, "Freigabe:"), "\A(?:FSK\s*)?(0|6|12|16|18|o\.\s*A\.)\z", RegexOptions.IgnoreCase)
                If rating.Success Then
                    Dim value = rating.Groups(1).Value
                    movie.Certifications.Add("Germany:" & If(Char.IsDigit(value(0)), value, "0"))
                End If
            End If
            Return movie
        End Function

        Private Shared Function DetailValue(details As HtmlNode, label As String) As String
            Dim key = details.SelectNodes(".//dt")?.FirstOrDefault(Function(node) String.Equals(NodeText(node), label, StringComparison.OrdinalIgnoreCase))
            Return NodeText(key?.SelectSingleNode("following-sibling::*[1][self::dd]"))
        End Function

        Private Shared Function NodeText(node As HtmlNode) As String
            Return Regex.Replace(HttpUtility.HtmlDecode(If(node?.InnerText, "")), "\s+", " ").Trim()
        End Function

        Private Shared Function ParsePlot(document As HtmlDocument) As String
            Dim body = document.DocumentNode.SelectSingleNode("//*[contains(concat(' ', normalize-space(@class), ' '), ' bodytext ')][h5[normalize-space()='Inhaltsangabe']]")
            Dim paragraphs = body?.SelectNodes("./p[not(contains(@class,'flagline_author'))]")
            If paragraphs Is Nothing Then Return String.Empty
            Dim text = String.Join(Environment.NewLine & Environment.NewLine, paragraphs.Select(
                Function(p) HttpUtility.HtmlDecode(Regex.Replace(Regex.Replace(p.InnerHtml, "<br\s*/?>", Environment.NewLine, RegexOptions.IgnoreCase),
                                                                  "<[^>]+>", "")).Trim()))
            Dim heading = NodeText(body.SelectSingleNode("./h4"))
            If heading.EndsWith("...", StringComparison.Ordinal) AndAlso text.StartsWith("...", StringComparison.Ordinal) Then
                text = heading.Substring(0, heading.Length - 3).TrimEnd() & " " & text.Substring(3).TrimStart()
            End If
            Return StringUtils.CleanPlotOutline(text)
        End Function
    End Class
End Namespace
