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
Imports System.IO
Imports System.Text.RegularExpressions
Imports System.Threading
Imports System.Threading.Tasks

Namespace TelevisionTunes

    Public Class Scraper
        Private Shared ReadOnly Logger As Logger = LogManager.GetCurrentClassLogger()
        Private Const ResultLimit As Integer = 20
        Private Const HtmlLimit As Integer = 2 * 1024 * 1024
        Private Const AudioLimit As Integer = 16 * 1024 * 1024
        Private Shared ReadOnly CatalogBudget As TimeSpan = TimeSpan.FromSeconds(16)
        Private Shared ReadOnly DownloadBudget As TimeSpan = TimeSpan.FromSeconds(16)
        Private Shared ReadOnly DefaultScraper As New Scraper(New Uri("https://televisiontunes.com/"),
                                                               TimeSpan.FromSeconds(8), TimeSpan.FromMinutes(5), ResultLimit)
        Private Shared ReadOnly CardStart As Regex = MakePattern("<div\b[^>]*\bclass\s*=\s*[""'][^""']*\bsong-item-wrap\b[^""']*[""'][^>]*>")
        Private Shared ReadOnly Anchor As Regex = MakePattern("<a\b(?<attrs>[^>]*)>(?<text>.*?)</a\s*>")
        Private Shared ReadOnly PlayerLink As Regex = MakePattern("playInBar\(\s*'(?<url>(?:\\.|[^'\\])*)'")
        Private Shared ReadOnly FieldTag As Regex = MakePattern("<(?:input|audio|source)\b[^>]*>")
        Private Shared ReadOnly LegacyResult As Regex = MakePattern("<div\b[^>]*\bclass\s*=\s*[""']jp-title[""'][^>]*>\s*<ul\b[^>]*>\s*<li\b[^>]*>\s*<a\b(?<attrs>[^>]*)>(?<text>.*?)</a\s*>")

        Private ReadOnly _site As Uri
        Private ReadOnly _requestTimeout As TimeSpan
        Private ReadOnly _limit As Integer
        Private ReadOnly _catalogs As TimedCache(Of Song())
        Private ReadOnly _details As TimedCache(Of Uri)

        Public Sub New(sOriginalTitle As String)
            ThemeList = DefaultScraper.Search(sOriginalTitle, Nothing)
        End Sub

        Friend Sub New(site As Uri, requestTimeout As TimeSpan, cacheLifetime As TimeSpan, limit As Integer)
            _site = site
            _requestTimeout = requestTimeout
            _limit = Math.Min(ResultLimit, Math.Max(0, limit))
            _catalogs = New TimedCache(Of Song())(cacheLifetime, 64)
            _details = New TimedCache(Of Uri)(cacheLifetime, 128)
        End Sub

        Public Property ThemeList As List(Of MediaContainers.MediaFile)

        Public Shared Function FindThemes(title As String, cancellationPending As Func(Of Boolean)) As List(Of MediaContainers.MediaFile)
            Return DefaultScraper.Search(title, cancellationPending)
        End Function

        Friend Function Search(title As String, cancellationPending As Func(Of Boolean)) As List(Of MediaContainers.MediaFile)
            ThrowIfCancelled(cancellationPending)
            Dim results As New List(Of MediaContainers.MediaFile)
            If String.IsNullOrWhiteSpace(title) OrElse _limit = 0 Then
                Logger.Trace("[TelevisionTunes] Catalog requests=0; candidates=0; outcome={0}",
                             If(_limit = 0, "disabled-limit", "empty-title"))
                Return results
            End If
            Dim query = title.Trim()
            Dim searchPage As New Uri(_site, "search?q=" & Uri.EscapeDataString(query))
            Dim key = searchPage.AbsoluteUri
            Dim elapsed = Stopwatch.StartNew()
            Dim requestCount As Integer
            Dim counts As New SearchCounts
            Dim outcome As String = "cache-hit"
            Dim songs = _catalogs.Read(key)
            If songs Is Nothing Then
                outcome = "complete"
                Dim catalog As New List(Of Song)
                Dim pages As New HashSet(Of String)(StringComparer.Ordinal)
                Dim songUrls As New HashSet(Of String)(StringComparer.Ordinal)
                While searchPage IsNot Nothing AndAlso catalog.Count < _limit
                    If elapsed.Elapsed >= CatalogBudget OrElse pages.Count >= ResultLimit Then
                        outcome = "budget"
                        Exit While
                    End If
                    If Not pages.Add(searchPage.AbsoluteUri) Then
                        outcome = "pagination-loop"
                        Exit While
                    End If
                    requestCount += 1
                    Dim pageBytes = Fetch(searchPage, HtmlLimit, elapsed, CatalogBudget, cancellationPending)
                    If pageBytes Is Nothing Then
                        outcome = "request-failed"
                        Exit While
                    End If
                    Dim html = DecodeHtml(pageBytes)
                    Try
                        Dim foundSong As Boolean = False
                        Dim scannedBefore = counts.Scanned
                        For Each song In ReadSongs(html, searchPage, counts)
                            ThrowIfCancelled(cancellationPending)
                            foundSong = True
                            If songUrls.Add(song.Page.AbsoluteUri) Then catalog.Add(song)
                            If catalog.Count = _limit Then Exit For
                        Next
                        If Not foundSong Then
                            outcome = If(counts.Scanned = scannedBefore, "no-song-markup", "filtered")
                            Exit While
                        End If
                        If catalog.Count = _limit Then outcome = "limit"
                        searchPage = If(catalog.Count = _limit, Nothing, GetNextPage(html, searchPage, query))
                    Catch ex As RegexMatchTimeoutException
                        outcome = "parse-timeout"
                        Exit While
                    End Try
                End While
                Dim alternateTitle = query.Replace(": ", " - ")
                If alternateTitle <> query AndAlso catalog.Count < _limit AndAlso elapsed.Elapsed < CatalogBudget AndAlso
                    {"complete", "no-song-markup", "filtered"}.Contains(outcome) AndAlso
                    Not catalog.Any(Function(song) IsExactSongPage(song, alternateTitle)) Then
                    requestCount += 1
                    Dim alternatePage As New Uri(_site, "search?q=" & Uri.EscapeDataString(alternateTitle))
                    Dim alternateBytes = Fetch(alternatePage, HtmlLimit, elapsed, CatalogBudget, cancellationPending)
                    If alternateBytes Is Nothing Then
                        outcome = "alternate-request-failed"
                    Else
                        Try
                            Dim exact = ReadSongs(DecodeHtml(alternateBytes), alternatePage, counts).
                                FirstOrDefault(Function(song) IsExactSongPage(song, alternateTitle))
                            If exact IsNot Nothing AndAlso songUrls.Add(exact.Page.AbsoluteUri) Then
                                catalog.Insert(0, exact)
                                outcome = "alternate-title"
                            End If
                        Catch ex As RegexMatchTimeoutException
                            outcome = "parse-timeout"
                        End Try
                    End If
                End If
                ThrowIfCancelled(cancellationPending)
                songs = catalog.ToArray()
                If (outcome = "alternate-title" OrElse
                    (searchPage Is Nothing AndAlso {"complete", "limit"}.Contains(outcome))) AndAlso
                    songs.Length > 0 Then _catalogs.Store(key, songs)
            End If

            For Each song In songs
                Dim candidate As New MediaContainers.MediaFile With {
                    .Title = song.Title, .Scraper = "TelevisionTunes", .Source = "TelevisionTunes",
                    .UrlWebsite = song.Page.AbsoluteUri, .ThemeDownload = AddressOf DownloadTheme
                }
                If song.Audio IsNot Nothing Then
                    candidate.Streams.AudioStreams.Add(New MediaContainers.MediaFile.AudioStream With {
                        .Codec = Enums.AudioCodec.MP3, .FileExtension = ".mp3", .StreamUrl = song.Audio.AbsoluteUri
                    })
                End If
                results.Add(candidate)
            Next
            Logger.Trace("[TelevisionTunes] Catalog requests={0}; candidates={1}; elapsedMs={2}; examined={3}; outcome={4}",
                         requestCount, results.Count, elapsed.ElapsedMilliseconds, counts.Scanned, outcome)
            Return results
        End Function

        Private Shared Function IsExactSongPage(song As Song, title As String) As Boolean
            Dim slug = Uri.UnescapeDataString(Path.GetFileNameWithoutExtension(song.Page.AbsolutePath)).Replace("_", " ")
            Return slug.Equals(title, StringComparison.OrdinalIgnoreCase)
        End Function

        Private Iterator Function ReadSongs(html As String, page As Uri, counts As SearchCounts) As IEnumerable(Of Song)
            Dim current = CardStart.Match(html)
            Dim hasCards = current.Success
            While current.Success
                counts.Scanned += 1
                Dim start = current.Index + current.Length
                current = current.NextMatch()
                Dim endIndex = If(current.Success, current.Index, html.Length)
                Dim card = html.Substring(start, endIndex - start)
                Dim link = Anchor.Matches(card).Cast(Of Match)().FirstOrDefault(
                    Function(item) HasClass(item.Groups("attrs").Value, "song-info"))
                If link Is Nothing Then Continue While
                Dim songPage = SiteUrl(page, Attribute(link.Groups("attrs").Value, "href"))
                If songPage Is Nothing OrElse Not songPage.AbsolutePath.EndsWith(".html", StringComparison.OrdinalIgnoreCase) Then Continue While
                Dim text = link.Groups("text").Value
                Dim title = CardText(text, "song-title")
                Dim version = CardText(text, "song-version")
                If String.IsNullOrEmpty(title) Then title = PlainText(text)
                If Not String.IsNullOrEmpty(version) AndAlso Not version.Equals("Main Theme", StringComparison.OrdinalIgnoreCase) Then title &= " - " & version

                Dim audio As Uri = Nothing
                Dim player = PlayerLink.Match(System.Web.HttpUtility.HtmlDecode(card.Substring(0, link.Index)))
                If player.Success Then
                    audio = AudioUrl(page, player.Groups("url").Value.Replace("\'", "'").Replace("\/", "/"))
                End If
                If Not String.IsNullOrWhiteSpace(title) Then Yield New Song(title, songPage, audio)
            End While

            If Not hasCards Then
                For Each item As Match In LegacyResult.Matches(html)
                    counts.Scanned += 1
                    Dim songPage = SiteUrl(page, Attribute(item.Groups("attrs").Value, "href"))
                    Dim title = PlainText(item.Groups("text").Value)
                    If songPage IsNot Nothing AndAlso songPage.AbsolutePath.EndsWith(".html", StringComparison.OrdinalIgnoreCase) AndAlso title.Length > 0 Then
                        Yield New Song(title, songPage, Nothing)
                    End If
                Next
            End If
        End Function

        Private Function GetNextPage(html As String, page As Uri, query As String) As Uri
            For Each item As Match In Anchor.Matches(html)
                Dim attrs = item.Groups("attrs").Value
                Dim text = PlainText(item.Groups("text").Value).Trim(" "c, "»"c, "›"c, "→"c)
                If Not Attribute(attrs, "rel").Split(" "c).Contains("next", StringComparer.OrdinalIgnoreCase) AndAlso
                    Not text.Equals("Next", StringComparison.OrdinalIgnoreCase) AndAlso
                    Not Attribute(attrs, "aria-label").Equals("Next page", StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim nextPage = SiteUrl(page, Attribute(attrs, "href"))
                If nextPage IsNot Nothing AndAlso {"/search", "/search.php"}.Contains(nextPage.AbsolutePath) AndAlso
                    String.Equals(System.Web.HttpUtility.ParseQueryString(nextPage.Query)("q"), query, StringComparison.OrdinalIgnoreCase) Then Return nextPage
            Next
            Return Nothing
        End Function

        Private Function DownloadTheme(candidate As MediaContainers.MediaFile, cancellationPending As Func(Of Boolean)) As Boolean
            ThrowIfCancelled(cancellationPending)
            Dim page = SiteUrl(_site, candidate.UrlWebsite)
            If page Is Nothing Then Return False
            Dim audio = AudioUrl(page, candidate.UrlAudioStream)
            If audio Is Nothing Then audio = AudioUrl(page, candidate.Streams.AudioStreams.FirstOrDefault()?.StreamUrl)
            Dim elapsed = Stopwatch.StartNew()
            Dim bytes = If(audio IsNot Nothing, Fetch(audio, AudioLimit, elapsed, DownloadBudget, cancellationPending), Nothing)
            If Not IsMp3(bytes) Then
                Dim alternate = ResolveDetails(page, elapsed, cancellationPending)
                If alternate Is Nothing OrElse alternate.Equals(audio) Then Return False
                audio = alternate
                bytes = Fetch(audio, AudioLimit, elapsed, DownloadBudget, cancellationPending)
                If Not IsMp3(bytes) Then
                    _details.Remove(page.AbsoluteUri)
                    Return False
                End If
            End If
            ThrowIfCancelled(cancellationPending)
            candidate.FileOriginal.LoadFromBuffer(bytes, ".mp3")
            candidate.UrlAudioStream = audio.AbsoluteUri
            Logger.Trace("[TelevisionTunes] Theme downloaded; elapsedMs={0}", elapsed.ElapsedMilliseconds)
            Return True
        End Function

        Private Function ResolveDetails(page As Uri, elapsed As Stopwatch, cancellationPending As Func(Of Boolean)) As Uri
            Dim key = page.AbsoluteUri
            Dim cached = _details.Read(key)
            If cached IsNot Nothing Then Return cached
            Dim bytes = Fetch(page, HtmlLimit, elapsed, DownloadBudget, cancellationPending)
            If bytes Is Nothing Then Return Nothing
            Logger.Trace("[TelevisionTunes] Song details requested")
            Dim html = DecodeHtml(bytes)
            Try
                For Each item As Match In Anchor.Matches(html)
                    Dim audio = AudioUrl(page, Attribute(item.Groups("attrs").Value, "href"))
                    If audio IsNot Nothing AndAlso audio.AbsolutePath = "/download.php" Then
                        _details.Store(key, audio)
                        Return audio
                    End If
                Next
                For Each field As Match In FieldTag.Matches(html)
                    Dim id = Attribute(field.Value, "id")
                    Dim url = Attribute(field.Value, If(id = "song_name", "value", "src"))
                    If id <> "song_name" AndAlso Not field.Value.StartsWith("<source", StringComparison.OrdinalIgnoreCase) AndAlso
                        Not field.Value.StartsWith("<audio", StringComparison.OrdinalIgnoreCase) Then Continue For
                    Dim audio = AudioUrl(page, url)
                    If audio Is Nothing Then Continue For
                    _details.Store(key, audio)
                    Return audio
                Next
            Catch ex As RegexMatchTimeoutException
                Logger.Warn("[TelevisionTunes] Song markup exceeded the parsing deadline")
            End Try
            Return Nothing
        End Function

        Private Function Fetch(url As Uri, maxBytes As Integer, elapsed As Stopwatch, budget As TimeSpan,
                               cancelled As Func(Of Boolean)) As Byte()
            ThrowIfCancelled(cancelled)
            Dim remaining = budget - elapsed.Elapsed
            If remaining <= TimeSpan.Zero Then Return Nothing
            Using deadline As New CancellationTokenSource(If(remaining < _requestTimeout, remaining, _requestTimeout))
                Dim token = deadline.Token
                Dim pending = Task.Run(Function()
                                           Using transport As New HTTP()
                                               Return transport.DownloadBuffer(url, maxBytes, token)
                                           End Using
                                       End Function, token)
                Try
                    While Task.WaitAny({pending}, 50, token) = -1
                        If If(cancelled?.Invoke(), False) Then deadline.Cancel()
                    End While
                    ThrowIfCancelled(cancelled)
                    token.ThrowIfCancellationRequested()
                    Return pending.GetAwaiter().GetResult()
                Catch ex As Exception
                    Dim observe = pending.ContinueWith(Sub(failed) GC.KeepAlive(failed.Exception), CancellationToken.None,
                                                       TaskContinuationOptions.OnlyOnFaulted Or TaskContinuationOptions.ExecuteSynchronously,
                                                       TaskScheduler.Default)
                    ThrowIfCancelled(cancelled)
                    Logger.Warn("[TelevisionTunes] Request failed: {0}", If(deadline.IsCancellationRequested, "deadline exceeded", ex.GetType().Name))
                    Return Nothing
                End Try
            End Using
        End Function

        Private Function SiteUrl(page As Uri, value As String) As Uri
            Dim url As Uri = Nothing
            If String.IsNullOrWhiteSpace(value) OrElse Not Uri.TryCreate(page, value, url) Then Return Nothing
            If _site.IdnHost = "televisiontunes.com" AndAlso
                (url.IdnHost = _site.IdnHost OrElse url.IdnHost = "www.televisiontunes.com") AndAlso
                url.IsDefaultPort AndAlso (url.Scheme = Uri.UriSchemeHttp OrElse url.Scheme = Uri.UriSchemeHttps) Then
                url = New UriBuilder(url) With {.Host = _site.Host, .Scheme = Uri.UriSchemeHttps, .Port = -1, .Fragment = String.Empty}.Uri
            End If
            If url.IdnHost <> _site.IdnHost OrElse url.Scheme <> _site.Scheme OrElse url.Port <> _site.Port OrElse url.UserInfo.Length > 0 Then Return Nothing
            Return url
        End Function

        Private Function AudioUrl(page As Uri, value As String) As Uri
            Dim url = SiteUrl(page, value)
            If url Is Nothing Then Return Nothing
            If url.AbsolutePath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) OrElse
                (url.AbsolutePath = "/download.php" AndAlso Not String.IsNullOrEmpty(System.Web.HttpUtility.ParseQueryString(url.Query)("f"))) OrElse
                url.AbsolutePath.StartsWith("/song/download/", StringComparison.OrdinalIgnoreCase) Then Return url
            Return Nothing
        End Function

        Private Shared Function DecodeHtml(bytes As Byte()) As String
            Using reader As New StreamReader(New MemoryStream(bytes, writable:=False))
                Return reader.ReadToEnd()
            End Using
        End Function

        Private Shared Function IsMp3(bytes As Byte()) As Boolean
            Return bytes IsNot Nothing AndAlso bytes.Length >= 4 AndAlso
                ((bytes(0) = 73 AndAlso bytes(1) = 68 AndAlso bytes(2) = 51) OrElse
                 (bytes(0) = &HFF AndAlso (bytes(1) And &HE0) = &HE0))
        End Function

        Private Shared Function MakePattern(pattern As String) As Regex
            Return New Regex(pattern, RegexOptions.IgnoreCase Or RegexOptions.Singleline Or RegexOptions.CultureInvariant,
                             TimeSpan.FromSeconds(1))
        End Function

        Private Shared Function Attribute(markup As String, name As String) As String
            Dim value = MakePattern("(?:^|\s)" & Regex.Escape(name) & "\s*=\s*(?:""(?<v>[^""]*)""|'(?<v>[^']*)'|(?<v>[^\s>]+))").Match(markup)
            Return System.Web.HttpUtility.HtmlDecode(value.Groups("v").Value).Trim()
        End Function

        Private Shared Function HasClass(markup As String, name As String) As Boolean
            Return Regex.Split(Attribute(markup, "class"), "\s+").Contains(name, StringComparer.OrdinalIgnoreCase)
        End Function

        Private Shared Function CardText(markup As String, className As String) As String
            Dim node = MakePattern("<div\b[^>]*\bclass\s*=\s*[""'][^""']*\b" & className & "\b[^""']*[""'][^>]*>(.*?)</div\s*>").Match(markup)
            Return If(node.Success, PlainText(node.Groups(1).Value), String.Empty)
        End Function

        Private Shared Function PlainText(markup As String) As String
            Return System.Web.HttpUtility.HtmlDecode(MakePattern("<[^>]+>").Replace(markup, String.Empty)).Trim()
        End Function

        Private Shared Sub ThrowIfCancelled(cancelled As Func(Of Boolean))
            If If(cancelled?.Invoke(), False) Then Throw New OperationCanceledException()
        End Sub

        Private NotInheritable Class SearchCounts
            Public Property Scanned As Integer
        End Class

        Private NotInheritable Class Song
            Public ReadOnly Title As String
            Public ReadOnly Page As Uri
            Public ReadOnly Audio As Uri

            Public Sub New(title As String, page As Uri, audio As Uri)
                Me.Title = title
                Me.Page = page
                Me.Audio = audio
            End Sub
        End Class

        Private NotInheritable Class TimedCache(Of T As Class)
            Private ReadOnly _entries As New Dictionary(Of String, (Expires As DateTime, Value As T))(StringComparer.Ordinal)
            Private ReadOnly _lifetime As TimeSpan
            Private ReadOnly _capacity As Integer

            Public Sub New(lifetime As TimeSpan, capacity As Integer)
                _lifetime = lifetime
                _capacity = capacity
            End Sub

            Public Function Read(key As String) As T
                SyncLock _entries
                    Dim entry As (Expires As DateTime, Value As T) = Nothing
                    If Not _entries.TryGetValue(key, entry) Then Return Nothing
                    If entry.Expires > DateTime.UtcNow Then Return entry.Value
                    _entries.Remove(key)
                    Return Nothing
                End SyncLock
            End Function

            Public Sub Store(key As String, value As T)
                SyncLock _entries
                    If _entries.Count >= _capacity AndAlso Not _entries.ContainsKey(key) Then
                        _entries.Remove(_entries.OrderBy(Function(item) item.Value.Expires).First().Key)
                    End If
                    _entries(key) = (DateTime.UtcNow.Add(_lifetime), value)
                End SyncLock
            End Sub

            Public Sub Remove(key As String)
                SyncLock _entries
                    _entries.Remove(key)
                End SyncLock
            End Sub
        End Class
    End Class
End Namespace
