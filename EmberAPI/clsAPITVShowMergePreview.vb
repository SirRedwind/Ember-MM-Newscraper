Option Strict On

Imports System.Globalization
Imports System.Text.RegularExpressions
Imports EmberAPI.MediaContainers
Imports NLog

Friend NotInheritable Class TVShowMergePreview
    Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()
    Private ReadOnly _stored As TVShow
    Private ReadOnly _language As String
    Private ReadOnly _identity As (IMDb As String, TMDb As Integer, TVDb As Integer)
    Private ReadOnly _identityConflict As Boolean
    Private ReadOnly _sources As (Name As String, Priority As Integer, Show As TVShow)()
    Private ReadOnly _decisions As New List(Of Decision)

    Private Structure Sample
        Public Key As String
        Public Count As Integer
        Public Complete As Boolean
    End Structure

    Private Structure Candidate
        Public Source As String
        Public Language As String
        Public Fit As Integer
        Public Value As Sample
        Public Confirmed As Boolean
        Public NormalizedValue As Sample?
    End Structure

    Private NotInheritable Class Decision
        Public Field As String
        Public Read As Func(Of TVShow, Sample)
        Public Stored As Sample
        Public Candidates As Candidate()
        Public Proposed As Sample
        Public Pick As String
        Public Reason As String
        Public Locked As Boolean
        Public Write As Action(Of TVShow, String)
        Public Eligible As Boolean
        Public Derived As Boolean
    End Class

    Friend Shared Function TryCapture(stored As TVShow, language As String, options As Structures.ScrapeOptions,
                                      sources As List(Of (Name As String, Priority As Integer, Show As TVShow))) As TVShowMergePreview
        If sources Is Nothing OrElse Not (logger.IsTraceEnabled OrElse Master.eSettings.TVShowScraperApplyVerifiedMerge) Then Return Nothing
        Try
            Return New TVShowMergePreview(stored, language, options, Master.eSettings, sources)
        Catch ex As Exception
            logger.Warn("[TV Show Merge Preview] Capture failed: {0}", ex.GetType().Name)
            Return Nothing
        End Try
    End Function

    Private Sub New(stored As TVShow, language As String, options As Structures.ScrapeOptions, settings As Settings,
                    sources As List(Of (Name As String, Priority As Integer, Show As TVShow)))
        _stored = stored
        _language = Clean(language)
        _identity = (If(Regex.IsMatch(If(stored.UniqueIDs.IMDbId, ""), "\Att[0-9]{7,}\z", RegexOptions.IgnoreCase), stored.UniqueIDs.IMDbId, ""),
            stored.UniqueIDs.TMDbId, stored.UniqueIDs.TVDbId)
        _sources = sources.OrderBy(Function(s) s.Priority).ThenBy(Function(s) s.Name, StringComparer.Ordinal).ToArray()

        Add("Title", Function(show) Text(show.Title), options.bMainTitle, settings.TVScraperShowTitle, settings.TVLockShowTitle,
            write:=Sub(show, value) show.Title = value, derived:=settings.TVScraperShowOriginalTitleAsTitle)
        Add("OriginalTitle", Function(show) Text(show.OriginalTitle), options.bMainOriginalTitle, settings.TVScraperShowOriginalTitle, settings.TVLockShowOriginalTitle)
        Add("Plot", Function(show) Text(show.Plot), options.bMainPlot, settings.TVScraperShowPlot, settings.TVLockShowPlot,
            write:=Sub(show, value) show.Plot = value)
        Add("Tagline", Function(show) Text(show.Tagline), options.bMainTagline, settings.TVScraperShowTagline, settings.TVLockShowTagline,
            write:=Sub(show, value) show.Tagline = value)
        Add("Premiered", Function(show) Text(show.Premiered), options.bMainPremiered, settings.TVScraperShowPremiered, settings.TVLockShowPremiered)
        Add("Runtime", Function(show) Text(show.Runtime), options.bMainRuntime, settings.TVScraperShowRuntime, settings.TVLockShowRuntime)
        Add("Status", Function(show) Text(show.Status), options.bMainStatus, settings.TVScraperShowStatus, settings.TVLockShowStatus)
        Add("MPAA", Function(show) Text(show.MPAA), options.bMainMPAA, settings.TVScraperShowMPAA, settings.TVLockShowMPAA)
        Add("EpisodeGuide", Function(show) Text(show.EpisodeGuide.URL), options.bMainEpisodeGuide, settings.TVScraperShowEpiGuideURL, False)
        Add("UserRating", Function(show) Text(If(show.UserRatingSpecified, show.UserRating.ToString(CultureInfo.InvariantCulture), Nothing)), options.bMainUserRating, settings.TVScraperShowUserRating, settings.TVLockShowUserRating)
        Add("Actors", Function(show) Rows(show.Actors.Where(Function(actor) actor IsNot Nothing).Select(Function(actor) actor.Name & "|" & actor.Role & "|" & actor.URLOriginal)), options.bMainActors, settings.TVScraperShowActors, settings.TVLockShowActors)
        Add("Certifications", Function(show) Rows(show.Certifications), options.bMainCertifications, settings.TVScraperShowCert, settings.TVLockShowCert)
        Add("Countries", Function(show) Rows(show.Countries), options.bMainCountries, settings.TVScraperShowCountry, settings.TVLockShowCountry,
            normalize:=Function(show) Rows(APIXML.CountryMapping.PreviewMapping(
                If(settings.TVScraperShowCountryLimit > 0, show.Countries.Take(settings.TVScraperShowCountryLimit), show.Countries))))
        Add("Creators", Function(show) Rows(show.Creators), options.bMainCreators, settings.TVScraperShowCreators, settings.TVLockShowCreators)
        Add("Genres", Function(show) Rows(show.Genres), options.bMainGenres, settings.TVScraperShowGenre, settings.TVLockShowGenre)
        Add("Studios", Function(show) Rows(show.Studios), options.bMainStudios, settings.TVScraperShowStudio, settings.TVLockShowStudio)

        Dim shows = _sources.Select(Function(s) s.Show).Prepend(stored).ToArray()
        For Each idType In shows.SelectMany(Function(show) show.UniqueIDs.Items.Select(Function(id) id.Type)).
            Where(Function(key) Not String.IsNullOrEmpty(key)).Distinct(StringComparer.Ordinal).OrderBy(Function(key) key, StringComparer.Ordinal)
            Dim key = idType
            Add("id." & Clean(key), Function(show) Text(show.UniqueIDs.Items.FirstOrDefault(Function(id) id.Type = key)?.Value),
                True, True, False, identity:=True)
        Next
        _identityConflict = _decisions.Any(Function(d) d.Reason = "id-conflict" AndAlso
            (d.Field = "id.imdb" OrElse d.Field = "id.tmdb" OrElse d.Field = "id.tvdb"))
        Dim lockRatings = settings.TVLockShowRating AndAlso stored.RatingsSpecified
        For Each ratingType In shows.SelectMany(Function(show) show.Ratings.Items.Select(Function(rating) rating.Type)).
            Where(Function(key) Not String.IsNullOrEmpty(key)).Distinct(StringComparer.Ordinal).OrderBy(Function(key) key, StringComparer.Ordinal)
            Dim key = ratingType
            Dim field = If(key = "default", "rating.source.default", "rating." & Clean(key))
            Add(field, Function(show) Rating(show.Ratings.Items.FirstOrDefault(Function(r) r.Type = key)),
                options.bMainRating, settings.TVScraperShowRating, settings.TVLockShowRating, protectGroup:=lockRatings)
        Next
        Add("rating.default", Function(show) Text(show.Ratings.GetDefaultRating()?.Type), options.bMainRating,
            settings.TVScraperShowRating, settings.TVLockShowRating, protectGroup:=lockRatings)
        Dim defaultDecision = _decisions.Last()
        If options.bMainRating AndAlso settings.TVScraperShowRating AndAlso Not lockRatings Then
            Dim configured = "rating." & Clean(settings.TVScraperRatingDefaultType)
            If configured <> "rating.default" AndAlso _decisions.Any(Function(d) d.Field = configured AndAlso d.Proposed.Count > 0) Then
                defaultDecision.Proposed = Text(settings.TVScraperRatingDefaultType)
                defaultDecision.Pick = "setting"
                defaultDecision.Reason = "configured-default"
            Else
                defaultDecision.Proposed = defaultDecision.Stored
                defaultDecision.Pick = "library"
                defaultDecision.Reason = "keep-default"
            End If
        End If
    End Sub

    Private Sub Add(field As String, read As Func(Of TVShow, Sample), requested As Boolean, enabled As Boolean, locked As Boolean,
                    Optional identity As Boolean = False, Optional protectGroup As Boolean = False,
                    Optional write As Action(Of TVShow, String) = Nothing, Optional derived As Boolean = False,
                    Optional normalize As Func(Of TVShow, Sample) = Nothing)
        Dim before = read(_stored)
        Dim candidates = _sources.Select(
            Function(source)
                Dim language = "unknown"
                Dim label As String = Nothing
                If If(source.Show.ScrapedFieldLanguages?.TryGetValue(field, label), False) Then language = Clean(label)
                Return New Candidate With {.Source = Clean(source.Name) & "@" & source.Priority, .Value = read(source.Show),
                    .Language = language, .Fit = LanguageFit(language), .Confirmed = MatchesIdentity(source.Show.UniqueIDs),
                    .NormalizedValue = normalize?.Invoke(source.Show)}
            End Function).Where(Function(candidate) candidate.Value.Count > 0).ToArray()
        Dim decision As New Decision With {.Field = field, .Read = read, .Stored = before, .Candidates = candidates,
            .Proposed = before, .Pick = "library", .Locked = locked, .Write = write, .Eligible = requested AndAlso enabled, .Derived = derived}
        If locked AndAlso (before.Count > 0 OrElse protectGroup) Then
            decision.Reason = "locked"
        ElseIf Not requested Then
            decision.Reason = "not-requested"
        ElseIf Not enabled Then
            decision.Reason = "disabled"
        ElseIf identity AndAlso candidates.Select(Function(candidate) candidate.Value.Key).Append(before.Key).
            Where(Function(value) Not String.IsNullOrEmpty(value)).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any() Then
            decision.Reason = "id-conflict"
        ElseIf candidates.Length = 0 Then
            decision.Reason = "no-candidate"
        Else
            Dim bestFit = candidates.Max(Function(candidate) candidate.Fit)
            Dim eligible = candidates.Where(Function(candidate) candidate.Fit = bestFit).ToArray()
            Dim pick = eligible(0)
            If Not pick.Value.Complete Then
                For Each candidate In eligible.Skip(1)
                    If candidate.Value.Complete AndAlso (field.StartsWith("rating.", StringComparison.Ordinal) OrElse
                        ExtendsText(pick.Value.Key, candidate.Value.Key)) Then
                        pick = candidate
                        Exit For
                    End If
                Next
            End If
            decision.Pick = pick.Source
            decision.Proposed = pick.Value
            decision.Reason = If(pick.Fit > candidates(0).Fit, "language",
                                 If(pick.Value.Complete AndAlso Not candidates(0).Value.Complete, "completeness", "provider-priority"))
        End If
        _decisions.Add(decision)
    End Sub

    Friend Sub ApplyVerifiedText(actual As TVShow)
        For Each decision In _decisions.Where(Function(d) d.Write IsNot Nothing)
            Try
                Dim replacement = VerifiedReplacement(decision, decision.Read(actual), actual.UniqueIDs)
                If Not replacement.Choice.HasValue Then Continue For
                Dim chosen = replacement.Choice.Value
                decision.Write(actual, chosen.Value.Key)
                logger.Trace("[TV Show Verified Merge] field={0}; source={1}; reason={2}", decision.Field, chosen.Source, replacement.Reason)
            Catch ex As ArgumentException
                logger.Warn("[TV Show Verified Merge] field={0}; invalid text evidence", decision.Field)
            End Try
        Next
    End Sub

    Private Function VerifiedReplacement(decision As Decision, legacy As Sample, actualIds As UniqueidContainer) As (Choice As Candidate?, Reason As String)
        If decision.Locked Then Return (Nothing, "locked")
        If Not decision.Eligible Then Return (Nothing, decision.Reason)
        If decision.Derived Then Return (Nothing, "derived-title")
        If _identityConflict OrElse Not MatchesIdentity(actualIds) Then Return (Nothing, "identity-uncertain")
        If legacy.Count = 0 OrElse Same(legacy, decision.Stored) Then Return (Nothing, "keep-library")
        Dim origins = decision.Candidates.Where(Function(candidate) Same(candidate.Value, legacy)).ToArray()
        If origins.Length = 0 OrElse origins.Any(Function(origin) Not origin.Confirmed OrElse ReturnedLanguage(origin.Language).Length = 0) Then
            Return (Nothing, "provider-priority")
        End If
        If origins.Select(Function(origin) ReturnedLanguage(origin.Language)).Distinct(StringComparer.OrdinalIgnoreCase).Skip(1).Any() Then
            Return (Nothing, "ambiguous-language")
        End If

        For Each candidate In decision.Candidates
            If Not candidate.Confirmed OrElse candidate.Fit = 0 OrElse Not candidate.Value.Complete OrElse Same(candidate.Value, legacy) Then Continue For
            If decision.Candidates.Any(Function(other) Same(other.Value, candidate.Value) AndAlso
                Not String.Equals(ReturnedLanguage(other.Language), ReturnedLanguage(candidate.Language), StringComparison.OrdinalIgnoreCase)) Then Continue For
            If origins.All(Function(origin) origin.Fit = 0) Then Return (candidate, "language")
            If decision.Field = "Plot" AndAlso Not legacy.Complete AndAlso origins.All(Function(origin) origin.Fit > 0) AndAlso
                ExtendsText(legacy.Key, candidate.Value.Key) Then Return (candidate, "completeness")
        Next
        Return (Nothing, "provider-priority")
    End Function

    Private Function MatchesIdentity(ids As UniqueidContainer) As Boolean
        Dim imdb = ids.IMDbId
        Dim tmdb = ids.TMDbId
        Dim tvdb = ids.TVDbId
        Dim sameIMDb = _identity.IMDb.Length > 0 AndAlso String.Equals(imdb, _identity.IMDb, StringComparison.OrdinalIgnoreCase)
        Dim sameTMDb = _identity.TMDb > 0 AndAlso tmdb = _identity.TMDb
        Dim sameTVDb = _identity.TVDb > 0 AndAlso tvdb = _identity.TVDb
        Return (sameIMDb OrElse sameTMDb OrElse sameTVDb) AndAlso
            (_identity.IMDb.Length = 0 OrElse String.IsNullOrEmpty(imdb) OrElse sameIMDb) AndAlso
            (_identity.TMDb <= 0 OrElse tmdb <= 0 OrElse sameTMDb) AndAlso
            (_identity.TVDb <= 0 OrElse tvdb <= 0 OrElse sameTVDb)
    End Function

    Friend Sub LogComparison(actual As TVShow)
        Try
            Dim details = Describe(actual)
            logger.Trace("[TV Show Merge Preview] language={0}; providers={1}; fields={2}; same={3}; normalized={4}; rating-artifacts={5}; differing={6}", _language,
                         String.Join(",", _sources.Select(Function(s) Clean(s.Name) & "@" & s.Priority)), details.Length,
                         details.Count(Function(line) line.Contains("; comparison=same;")),
                         details.Count(Function(line) line.Contains("; comparison=normalized;")),
                         details.Count(Function(line) line.Contains("; comparison=legacy-rating-artifact;")),
                         details.Count(Function(line) line.Contains("; comparison=different;")))
            For Each line In details
                logger.Trace("[TV Show Merge Preview] {0}", line)
            Next
        Catch ex As Exception
            logger.Warn("[TV Show Merge Preview] Comparison failed: {0}", ex.GetType().Name)
        End Try
    End Sub

    Friend Function Describe(actual As TVShow) As String()
        Return _decisions.Select(
            Function(decision)
                Dim legacy = decision.Read(actual)
                Dim known = decision.Candidates.Where(Function(candidate) Same(candidate.Value, legacy) OrElse
                    (candidate.NormalizedValue.HasValue AndAlso Same(candidate.NormalizedValue.Value, legacy))).
                    Select(Function(candidate) candidate.Source)
                If Same(decision.Stored, legacy) AndAlso legacy.Count > 0 Then known = known.Prepend("library")
                Dim sources = String.Join(",", known)
                Dim proposed = decision.Proposed
                Dim pick = decision.Pick
                Dim reason = decision.Reason
                If decision.Write IsNot Nothing Then
                    Dim replacement = VerifiedReplacement(decision, legacy, actual.UniqueIDs)
                    proposed = If(replacement.Choice?.Value, legacy)
                    pick = If(replacement.Choice?.Source, If(sources.Length > 0, sources, "legacy"))
                    reason = replacement.Reason
                End If
                Dim comparison = If(Same(proposed, legacy), "same",
                    If(String.Equals(Normalized(proposed.Key), Normalized(legacy.Key), StringComparison.OrdinalIgnoreCase), "normalized", "different"))
                If comparison = "different" AndAlso decision.Field = "Countries" AndAlso legacy.Count > 0 AndAlso
                    decision.Candidates.Any(Function(candidate) candidate.Source = pick AndAlso candidate.NormalizedValue.HasValue AndAlso
                        Same(candidate.NormalizedValue.Value, legacy)) Then comparison = "normalized"
                If decision.Field = "rating.source.default" AndAlso decision.Proposed.Count > 0 AndAlso legacy.Count = 0 Then
                    comparison = "legacy-rating-artifact"
                End If
                Dim defaults = If(decision.Field = "rating.default",
                    "; legacy-default=" & Clean(legacy.Key) & "; proposed-default=" & Clean(decision.Proposed.Key), "")
                Return String.Format(CultureInfo.InvariantCulture,
                    "field={0}; lock={1}; legacy={2}; proposed={3}; reason={4}; comparison={5}; candidates={6}",
                    decision.Field, decision.Locked, If(sources.Length > 0, sources, If(legacy.Count = 0, "empty", "unattributed")),
                    pick, reason, comparison, String.Join(",", decision.Candidates.Select(
                        Function(c) String.Format(CultureInfo.InvariantCulture, "{0}[{1};size={2};complete={3}]", c.Source, c.Language, c.Value.Count, c.Value.Complete)))) & defaults
            End Function).ToArray()
    End Function

    Private Function LanguageFit(label As String) As Integer
        Dim language = ReturnedLanguage(label)
        Return If(language.Length > 0 AndAlso String.Equals(language, _language.Split("-"c)(0), StringComparison.OrdinalIgnoreCase), 1, 0)
    End Function

    Private Shared Function ReturnedLanguage(label As String) As String
        Dim match = Regex.Match(label, "\Areturned:([a-z]{2,3})(?:-[a-zA-Z0-9]{2,8})*\z", RegexOptions.IgnoreCase)
        Return If(match.Success, match.Groups(1).Value, "")
    End Function

    Private Shared Function Rating(value As RatingDetails) As Sample
        If value Is Nothing OrElse Not value.ValueSpecified Then Return Text(Nothing)
        Return New Sample With {.Key = String.Format(CultureInfo.InvariantCulture, "{0:R}|{1}|{2}", value.Value, value.Max, value.Votes),
            .Count = 1, .Complete = value.Max > 0 AndAlso value.Votes > 0}
    End Function

    Private Shared Function Text(value As String) As Sample
        Dim key = If(value, "").Trim()
        Return New Sample With {.Key = key, .Count = key.Length,
            .Complete = key.Length > 0 AndAlso Not (key.EndsWith("...", StringComparison.Ordinal) OrElse key.EndsWith("…", StringComparison.Ordinal))}
    End Function

    Private Shared Function Rows(values As IEnumerable(Of String)) As Sample
        Dim entries = values.Where(Function(value) Not String.IsNullOrWhiteSpace(value)).ToArray()
        Return New Sample With {.Key = String.Concat(entries.Select(Function(value) value.Length.ToString(CultureInfo.InvariantCulture) & ":" & value)),
            .Count = entries.Length, .Complete = entries.Length > 0}
    End Function

    Private Shared Function Same(left As Sample, right As Sample) As Boolean
        Return String.Equals(left.Key, right.Key, StringComparison.Ordinal)
    End Function

    Private Shared Function ExtendsText(truncated As String, candidate As String) As Boolean
        Dim prefix = Normalized(truncated.TrimEnd("."c, "…"c).TrimEnd())
        Dim full = Normalized(candidate)
        Return prefix.Split(" "c).Length >= 4 AndAlso full.Length > prefix.Length AndAlso full.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) AndAlso
            Not (Char.IsLetterOrDigit(prefix(prefix.Length - 1)) AndAlso Char.IsLetterOrDigit(full(prefix.Length))) AndAlso
            full.Skip(prefix.Length).Any(Function(c) Char.IsLetterOrDigit(c))
    End Function

    Private Shared Function Normalized(value As String) As String
        Return Regex.Replace(If(value, "").Normalize().Trim(), "\s+", " ")
    End Function

    Private Shared Function Clean(value As String) As String
        Return If(String.IsNullOrWhiteSpace(value), "unknown", Regex.Replace(value, "[^a-zA-Z0-9_.:-]", "_"))
    End Function
End Class
