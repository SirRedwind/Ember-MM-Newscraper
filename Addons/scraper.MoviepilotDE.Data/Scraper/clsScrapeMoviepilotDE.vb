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
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks
Imports EmberAPI
Imports HtmlAgilityPack
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq
Imports NLog

Namespace MoviepilotDE
    Public Class Scraper
        Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()
        Private Shared ReadOnly defaultClient As HttpClient = CreateClient(Nothing)
        Private ReadOnly _baseUri As Uri
        Private ReadOnly _budget As TimeSpan

        Public Sub New()
            Me.New(New Uri("https://www.moviepilot.de/"), TimeSpan.FromSeconds(8))
        End Sub

        Friend Sub New(baseUri As Uri, budget As TimeSpan)
            _baseUri = baseUri
            _budget = budget
        End Sub

        Public Function FetchMovie(originalTitle As String, title As String, year As String, imdbId As String,
                                   options As Structures.ScrapeOptions, language As String,
                                   cancellationPending As Func(Of Boolean)) As Interfaces.ModuleResult_Data_Movie
            If IsCancelled(cancellationPending) Then Return New Interfaces.ModuleResult_Data_Movie With {.Cancelled = True}
            Dim german = If(language, "").StartsWith("de", StringComparison.OrdinalIgnoreCase)
            Dim textRequested = options.bMainOutline OrElse options.bMainPlot
            If Not options.bMainCertifications AndAlso Not (german AndAlso textRequested) Then
                If textRequested Then
                    logger.Trace("[MoviepilotDE_Data] Skipped HTTP. Movie language {0} excludes German text and certifications are disabled.",
                                 If(String.IsNullOrWhiteSpace(language), "[unset]", language))
                Else
                    logger.Trace("[MoviepilotDE_Data] Skipped HTTP. No Moviepilot fields enabled after global and provider field filtering.")
                End If
                Return New Interfaces.ModuleResult_Data_Movie()
            End If

            Dim queries = {HttpUtility.HtmlDecode(If(originalTitle, "")).Trim(), HttpUtility.HtmlDecode(If(title, "")).Trim()}.
                Where(Function(value) value.Length > 0).GroupBy(AddressOf NormalizeTitle, StringComparer.OrdinalIgnoreCase).
                Select(Function(group) group.First()).ToArray()
            If queries.Length = 0 Then
                logger.Trace("[MoviepilotDE_Data] Skipped HTTP. No movie title available for search.")
                Return New Interfaces.ModuleResult_Data_Movie()
            End If

            Dim expectedYear = If(year, "").Trim()
            Dim expectedId = If(imdbId, "").Trim()
            Dim phase = "search"
            Using deadline As New CancellationTokenSource(_budget)
                Try
                    Dim proxy = GetConfiguredProxy()
                    Using proxyClient = If(proxy Is Nothing, Nothing, CreateClient(proxy))
                        Dim client = If(proxyClient, defaultClient)
                        Dim candidate As JObject = Nothing
                        For Each query In queries
                            Dim url As New Uri(_baseUri, "api/search_module?q=" & Uri.EscapeDataString(query) & "&search_type=movie&page=1")
                            Dim response = JObject.Parse(Download(client, url, phase, deadline, cancellationPending))
                            candidate = SelectCandidate(response, queries, expectedYear, expectedId)
                            If candidate IsNot Nothing Then Exit For
                        Next
                        If candidate Is Nothing Then
                            logger.Trace("[MoviepilotDE_Data] Skipped film details. Search found no unambiguous film match.")
                            Return New Interfaces.ModuleResult_Data_Movie()
                        End If

                        phase = "film details"
                        Dim page = Download(client, MovieLink(CStr(candidate("path"))), phase, deadline, cancellationPending)
                        Dim movie = ReadMovie(page, CStr(candidate("id")), expectedId, expectedYear, options, german)
                        If IsCancelled(cancellationPending) Then Return New Interfaces.ModuleResult_Data_Movie With {.Cancelled = True}
                        Return New Interfaces.ModuleResult_Data_Movie With {.Result = movie}
                    End Using
                Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse
                                           TypeOf ex Is IOException OrElse TypeOf ex Is InvalidDataException OrElse TypeOf ex Is JsonException
                    If IsCancelled(cancellationPending) Then Return New Interfaces.ModuleResult_Data_Movie With {.Cancelled = True}
                    Dim cause = ex.GetBaseException()
                    Dim reason = If(deadline.IsCancellationRequested, "time budget exceeded", cause.GetType().Name & ": " & cause.Message)
                    logger.Warn("[MoviepilotDE_Data] {0} failed: {1}", phase, reason)
                    Return New Interfaces.ModuleResult_Data_Movie With {.RetrievalFailed = True}
                End Try
            End Using
        End Function

        Private Function SelectCandidate(response As JObject, queries As String(), year As String, imdbId As String) As JObject
            Dim items = TryCast(response("items"), JArray)
            If items Is Nothing Then Throw New InvalidDataException("Search results were missing")
            If year.Length = 0 AndAlso imdbId.Length = 0 AndAlso If(response.Value(Of Integer?)("pages_count"), 0) > 1 Then Return Nothing

            Dim expectedTitles As New HashSet(Of String)(queries.Select(AddressOf NormalizeTitle), StringComparer.OrdinalIgnoreCase)
            Dim matches = items.OfType(Of JObject)().Where(
                Function(item) CStr(item("item_class")) = "Movie" AndAlso Not String.IsNullOrEmpty(CStr(item("id"))) AndAlso
                               MovieLink(CStr(item("path"))) IsNot Nothing AndAlso MatchesTitleAndYear(item, expectedTitles, year)).
                GroupBy(Function(item) CStr(item("id"))).Take(2).ToList()
            Return If(matches.Count = 1, matches(0).First(), Nothing)
        End Function

        Private Shared Function MatchesTitleAndYear(item As JObject, titles As HashSet(Of String), year As String) As Boolean
            Dim label = HttpUtility.HtmlDecode(If(CStr(item("meta")), ""))
            Dim parts = label.Split("|"c)
            Dim yearIndex = Array.FindIndex(parts, Function(part) Regex.IsMatch(part.Trim(), "\A(?:[A-Z]{2,3}(?:/[A-Z]{2,3})*\s+)?[0-9]{4}\z"))
            If year.Length > 0 AndAlso (year.Length <> 4 OrElse yearIndex < 0 OrElse
                Not parts(yearIndex).Trim().EndsWith(year, StringComparison.Ordinal)) Then Return False

            If titles.Contains(NormalizeTitle(CStr(item("title")))) Then Return True
            If yearIndex <= 0 Then Return False
            ' Moviepilot puts the original title ahead of the production country and year.
            Dim original = Regex.Split(parts(0), "\s*/\s*AT:\s*", RegexOptions.IgnoreCase)(0)
            Return titles.Contains(NormalizeTitle(original))
        End Function

        Private Shared Function NormalizeTitle(title As String) As String
            Dim value = HttpUtility.HtmlDecode(If(title, "")).Normalize(NormalizationForm.FormKC).
                Replace("’", "'").Replace("–", "-").Replace("—", "-")
            Return Regex.Replace(value, "\s+", " ").Trim()
        End Function

        Private Shared Function ReadMovie(page As String, selectedId As String, expectedId As String, expectedYear As String,
                                          options As Structures.ScrapeOptions, german As Boolean) As MediaContainers.Movie
            Dim script = Regex.Match(page, "<script\b[^>]*\bid\s*=\s*[""']__NEXT_DATA__[""'][^>]*>(?<json>.*?)</script\s*>",
                                     RegexOptions.IgnoreCase Or RegexOptions.Singleline)
            If Not script.Success Then Throw New InvalidDataException("Movie page data was missing")
            Dim details = TryCast(JObject.Parse(script.Groups("json").Value).SelectToken("props.initialProps.pageProps"), JObject)
            If details Is Nothing OrElse CStr(details("type")) <> "movie" OrElse CStr(details("id")) <> selectedId Then
                Throw New InvalidDataException("Movie page did not confirm the selected search result")
            End If
            Dim imdbId = If(CStr(details("imdbId")), "")
            If expectedId.Length > 0 AndAlso (imdbId.Length > 0 OrElse expectedYear.Length = 0) AndAlso
                Not String.Equals(imdbId, expectedId, StringComparison.OrdinalIgnoreCase) Then Return Nothing

            Dim movie As New MediaContainers.Movie With {.Scrapersource = "MOVIEPILOT"}
            If german AndAlso options.bMainOutline Then movie.Outline = ReadText(CStr(details("teaser")), synopsis:=False)
            If german AndAlso options.bMainPlot Then movie.Plot = ReadText(CStr(details("description")), synopsis:=True)
            If options.bMainCertifications Then
                Dim groups = TryCast(details("tagGroups"), JArray)
                If groups IsNot Nothing Then
                    Dim ages = groups.OfType(Of JObject)().Where(Function(group) CStr(group("title")) = "Altersfreigabe").
                        SelectMany(Function(group) If(TryCast(group("content"), JArray), New JArray()).OfType(Of JObject)()).
                        Select(Function(item) Regex.Match(If(CStr(item("href")), ""), "\A/filme/beste/fsk-(0|6|12|16|18)/?\z")).
                        Where(Function(m) m.Success).Select(Function(m) m.Groups(1).Value).Distinct().ToArray()
                    If ages.Length = 1 Then movie.Certifications.Add("Germany:" & ages(0))
                End If
            End If
            Return If(movie.OutlineSpecified OrElse movie.PlotSpecified OrElse movie.CertificationsSpecified, movie, Nothing)
        End Function

        Private Shared Function ReadText(fragment As String, synopsis As Boolean) As String
            If String.IsNullOrWhiteSpace(fragment) Then Return String.Empty
            Dim document As New HtmlDocument
            document.LoadHtml(fragment)
            Dim blocks = document.DocumentNode.SelectNodes("//p|//h2|//h3|//h4|//h5|//h6")
            If blocks Is Nothing Then Return PlainText(document.DocumentNode.InnerHtml)

            Dim values As New List(Of String)
            For Each block In blocks
                If synopsis Then
                    Dim first = block
                    If block.Name = "p" Then
                        first = block.ChildNodes.FirstOrDefault(
                            Function(node) node.NodeType <> HtmlNodeType.Text OrElse Not String.IsNullOrWhiteSpace(node.InnerText))
                    End If
                    If first IsNot Nothing AndAlso (first Is block OrElse first.Name = "b" OrElse first.Name = "strong") Then
                        Dim heading = PlainText(first.InnerHtml)
                        If Regex.IsMatch(heading, "\A(?:Hintergrund|Wissenswertes|Infos? zu|Informationen zu|Trivia|Besetzung|Kritik)\b", RegexOptions.IgnoreCase) Then Exit For
                        If first IsNot block AndAlso Regex.IsMatch(heading, "\A(?:Handlung|Inhalt)(?:\s|:|\z)", RegexOptions.IgnoreCase) Then first.Remove()
                    End If
                End If
                If block.Name <> "p" Then Continue For
                Dim value = PlainText(block.InnerHtml)
                If value.Length > 0 Then values.Add(value)
            Next
            Return String.Join(Environment.NewLine & Environment.NewLine, values)
        End Function

        Private Shared Function PlainText(html As String) As String
            Dim text = Regex.Replace(html, "<br\s*/?>", " ", RegexOptions.IgnoreCase)
            Return Regex.Replace(HttpUtility.HtmlDecode(Regex.Replace(text, "<[^>]+>", "")), "\s+", " ").Trim()
        End Function

        Private Function MovieLink(path As String) As Uri
            Dim url As Uri = Nothing
            If String.IsNullOrEmpty(path) OrElse Not Uri.TryCreate(_baseUri, path, url) OrElse Not SameOrigin(url) OrElse
                Not Regex.IsMatch(url.AbsolutePath, "\A/movies/[^/]+/?\z") Then Return Nothing
            Return url
        End Function

        Private Function SameOrigin(url As Uri) As Boolean
            Return url.Scheme = _baseUri.Scheme AndAlso url.Host = _baseUri.Host AndAlso url.Port = _baseUri.Port AndAlso
                String.IsNullOrEmpty(url.UserInfo)
        End Function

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
                logger.Trace("[MoviepilotDE_Data] {0} request elapsed={1} ms", phase, elapsed.ElapsedMilliseconds)
            End Try
        End Function

        Private Shared Function CreateClient(proxy As IWebProxy) As HttpClient
            Dim handler As New HttpClientHandler With {
                .AutomaticDecompression = DecompressionMethods.GZip Or DecompressionMethods.Deflate,
                .MaxAutomaticRedirections = 3
            }
            If proxy IsNot Nothing Then handler.Proxy = proxy
            Return New HttpClient(handler) With {.Timeout = Timeout.InfiniteTimeSpan}
        End Function

        Private Shared Function GetConfiguredProxy() As IWebProxy
            Dim settings = Master.eSettings
            If String.IsNullOrEmpty(settings.ProxyURI) OrElse settings.ProxyPort < 0 Then Return Nothing
            Dim proxy As New WebProxy(settings.ProxyURI, settings.ProxyPort) With {.BypassProxyOnLocal = True}
            Dim credentials = settings.ProxyCredentials
            proxy.Credentials = If(Not String.IsNullOrEmpty(credentials.UserName) AndAlso Not String.IsNullOrEmpty(credentials.Password),
                                   credentials, CredentialCache.DefaultCredentials)
            Return proxy
        End Function

        Private Shared Function IsCancelled(cancellationPending As Func(Of Boolean)) As Boolean
            Return cancellationPending IsNot Nothing AndAlso cancellationPending()
        End Function

        Private Shared Sub CheckCancellation(deadline As CancellationTokenSource, cancellationPending As Func(Of Boolean))
            If IsCancelled(cancellationPending) Then deadline.Cancel()
            deadline.Token.ThrowIfCancellationRequested()
        End Sub
    End Class
End Namespace
