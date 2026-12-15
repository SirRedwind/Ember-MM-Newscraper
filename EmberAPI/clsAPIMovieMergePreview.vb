Option Strict On

Imports System.Globalization
Imports System.Text.RegularExpressions
Imports EmberAPI.MediaContainers
Imports NLog

''' <summary>Captures candidate values before the existing movie merge mutates them.</summary>
Friend NotInheritable Class MovieMergePreview
    Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()
    Private ReadOnly _decisions As New List(Of Decision)
    Private ReadOnly _stored As Movie
    Private ReadOnly _language As String
    Private ReadOnly _ratingsEnabled As Boolean
    Private ReadOnly _ratingsLocked As Boolean
    Private ReadOnly _defaultRatingType As String
    Private ReadOnly _storedDefaultRating As String
    Private ReadOnly _sources As List(Of (Name As String, Priority As Integer, Movie As Movie))

    Private Structure Sample
        Public Key As String
        Public Size As Integer
        Public Truncated As Boolean
    End Structure

    Private NotInheritable Class Evidence
        Public Source As String
        Public Priority As Integer
        Public Language As String
        Public Fit As Integer
        Public Value As Sample
        Public Normalized As Sample?
    End Class

    Private NotInheritable Class Decision
        Public Field As String
        Public Read As Func(Of Movie, Sample)
        Public Stored As Sample
        Public Candidates As Evidence()
        Public Pick As Evidence
        Public Reason As String
        Public Locked As Boolean
        Public DistinctValues As Integer
    End Class

    Friend Shared Function TryCapture(stored As Movie, language As String, options As Structures.ScrapeOptions,
                                      sources As List(Of (Name As String, Priority As Integer, Movie As Movie))) As MovieMergePreview
        If sources Is Nothing OrElse Not logger.IsTraceEnabled Then Return Nothing
        Try
            Return New MovieMergePreview(stored, language, options, Master.eSettings, sources)
        Catch ex As Exception
            logger.Warn("[Movie Merge Preview] Capture failed: {0}", ex.GetType().Name)
            Return Nothing
        End Try
    End Function

    Private Sub New(stored As Movie, language As String, options As Structures.ScrapeOptions, settings As Settings,
                    sources As List(Of (Name As String, Priority As Integer, Movie As Movie)))
        _stored = stored
        _language = CleanLabel(If(language, String.Empty))
        _sources = sources.OrderBy(Function(source) source.Priority).ThenBy(Function(source) source.Name, StringComparer.Ordinal).ToList()
        _ratingsEnabled = options.bMainRating AndAlso settings.MovieScraperRating
        _ratingsLocked = settings.MovieLockRating AndAlso stored.RatingsSpecified
        _defaultRatingType = settings.MovieScraperRatingDefaultType
        _storedDefaultRating = stored.Ratings.GetDefaultRating()?.Type

        AddField("Title", Function(m) Text(m.Title), options.bMainTitle, settings.MovieScraperTitle, settings.MovieLockTitle)
        AddField("OriginalTitle", Function(m) Text(m.OriginalTitle), options.bMainOriginalTitle, settings.MovieScraperOriginalTitle, settings.MovieLockOriginalTitle)
        AddField("Plot", Function(m) Text(m.Plot, True), options.bMainPlot, settings.MovieScraperPlot, settings.MovieLockPlot)
        AddField("Outline", Function(m) Text(m.Outline, True), options.bMainOutline, settings.MovieScraperOutline, settings.MovieLockOutline)
        AddField("Tagline", Function(m) Text(m.Tagline), options.bMainTagline, settings.MovieScraperTagline, settings.MovieLockTagline)
        AddField("Premiered", Function(m) Text(m.Premiered), options.bMainPremiered, settings.MovieScraperPremiered, settings.MovieLockPremiered)
        AddField("Runtime", Function(m) Text(m.Runtime), options.bMainRuntime, settings.MovieScraperRuntime, settings.MovieLockRuntime)
        AddField("MPAA", Function(m) Text(m.MPAA), options.bMainMPAA, settings.MovieScraperMPAA, settings.MovieLockMPAA)
        AddField("Actors", Function(m) Rows(m.Actors.Where(Function(p) p IsNot Nothing).Select(Function(p) Encode({p.Name, p.Role, p.URLOriginal, p.IMDbId, p.TMDbId}))), options.bMainActors, settings.MovieScraperCast, settings.MovieLockActors)
        AddField("Directors", Function(m) Rows(m.Directors), options.bMainDirectors, settings.MovieScraperDirector, settings.MovieLockDirector)
        AddField("Credits", Function(m) Rows(m.Credits), True, settings.MovieScraperCredits, settings.MovieLockCredits)
        AddField("Genres", Function(m) Rows(m.Genres), options.bMainGenres, settings.MovieScraperGenre, settings.MovieLockGenre)
        AddField("Countries", Function(m) Rows(m.Countries), options.bMainCountries, settings.MovieScraperCountry, settings.MovieLockCountry)
        AddField("Certifications", Function(m) Rows(m.Certifications), options.bMainCertifications, settings.MovieScraperCert, settings.MovieLockCert)
        AddField("Studios", Function(m) Rows(m.Studios), options.bMainStudios, settings.MovieScraperStudio, settings.MovieLockStudio,
                 normalize:=Function(m) NormalizedStudios(m, settings))
        AddField("Collections", Function(m) Rows(m.Sets.Items.Where(Function(s) s IsNot Nothing).Select(Function(s) Encode({s.Title, s.Plot, s.UniqueIDs.TMDbId.ToString(CultureInfo.InvariantCulture)}))), True, settings.MovieScraperCollectionsAuto, settings.MovieLockCollections)
        AddField("Top250", Function(m) Text(If(m.Top250Specified, m.Top250.ToString(CultureInfo.InvariantCulture), Nothing)), options.bMainTop250, settings.MovieScraperTop250, settings.MovieLockTop250)
        AddField("Trailer", Function(m) Text(m.Trailer), options.bMainTrailer, settings.MovieScraperTrailer, settings.MovieLockTrailer,
                 normalize:=Function(m) Text(If(settings.MovieScraperXBMCTrailerFormat AndAlso YouTube.UrlUtils.IsYouTubeUrl(m.Trailer),
                                                StringUtils.ConvertFromYouTubeURLToKodiTrailerFormat(m.Trailer), m.Trailer)))
        AddField("UserRating", Function(m) Text(If(m.UserRatingSpecified, m.UserRating.ToString(CultureInfo.InvariantCulture), Nothing)), options.bMainUserRating, settings.MovieScraperUserRating, settings.MovieLockUserRating)

        Dim movies = _sources.Select(Function(source) source.Movie).Prepend(stored).ToArray()
        For Each type In movies.SelectMany(Function(m) m.UniqueIDs.Items.Select(Function(id) id.Type)).
            Where(Function(key) Not String.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).OrderBy(Function(key) key, StringComparer.Ordinal)
            Dim key = type
            Dim collectionId = key = "tmdbcol"
            AddField("id." & CleanLabel(key), Function(m) Text(m.UniqueIDs.Items.FirstOrDefault(Function(id) id.Type = key)?.Value),
                     Not collectionId OrElse options.bMainCollectionID, Not collectionId OrElse settings.MovieScraperCollectionID,
                     collectionId AndAlso settings.MovieLockCollectionID, identity:=True)
        Next

        For Each type In movies.SelectMany(Function(m) m.Ratings.Items.Select(Function(rating) rating.Type)).
            Where(Function(key) Not String.IsNullOrWhiteSpace(key)).Distinct(StringComparer.Ordinal).OrderBy(Function(key) key, StringComparer.Ordinal)
            Dim key = type
            AddField("rating." & CleanLabel(key), Function(m) RatingValue(m.Ratings.Items.FirstOrDefault(Function(r) r.Type = key)),
                     options.bMainRating, settings.MovieScraperRating, settings.MovieLockRating,
                     protectGroup:=stored.RatingsSpecified)
        Next
    End Sub

    Private Sub AddField(field As String, read As Func(Of Movie, Sample), requested As Boolean, enabled As Boolean, locked As Boolean,
                         Optional identity As Boolean = False, Optional protectGroup As Boolean = False,
                         Optional normalize As Func(Of Movie, Sample) = Nothing)
        Dim before = read(_stored)
        Dim candidates = _sources.Select(
            Function(source)
                Dim value = read(source.Movie)
                Dim language = FieldLanguage(source.Movie, field)
                Return New Evidence With {.Source = CleanLabel(source.Name), .Priority = source.Priority,
                                          .Language = language, .Fit = LanguageFit(language), .Value = value,
                                          .Normalized = If(normalize Is Nothing OrElse value.Size = 0, CType(Nothing, Sample?), normalize(source.Movie))}
            End Function).Where(Function(entry) entry.Value.Size > 0).ToArray()
        Dim distinctValues = candidates.Select(Function(entry) entry.Value.Key).
            Concat(If(before.Size > 0, {before.Key}, Array.Empty(Of String)())).Distinct(StringComparer.Ordinal).Count()
        Dim decision As New Decision With {.Field = field, .Read = read, .Stored = before, .Candidates = candidates,
                                          .Locked = locked, .DistinctValues = distinctValues}
        If locked AndAlso (before.Size > 0 OrElse protectGroup) Then
            decision.Reason = "locked"
        ElseIf Not requested Then
            decision.Reason = "not-requested"
        ElseIf Not enabled Then
            decision.Reason = "disabled"
        ElseIf identity AndAlso distinctValues > 1 Then
            decision.Reason = If(before.Size > 0, "retain-existing-on-id-conflict", "defer-id-conflict")
        Else
            decision.Pick = candidates.Where(Function(entry) If(entry.Normalized, entry.Value).Size > 0).
                OrderByDescending(Function(entry) entry.Fit).ThenBy(Function(entry) entry.Value.Truncated).
                ThenBy(Function(entry) entry.Priority).ThenBy(Function(entry) entry.Source, StringComparer.Ordinal).FirstOrDefault()
            If decision.Pick Is Nothing Then
                decision.Reason = If(candidates.Length = 0, "no-candidate", "normalized-empty")
            Else
                decision.Reason = If(decision.Pick.Fit > candidates(0).Fit, "language",
                                     If(candidates(0).Value.Truncated AndAlso Not decision.Pick.Value.Truncated, "completeness", "provider-priority"))
            End If
        End If
        _decisions.Add(decision)
    End Sub

    Friend Sub LogComparison(actual As Movie)
        Try
            Dim details = Describe(actual)
            logger.Trace("[Movie Merge Preview] requestedLanguage={0}; providers={1}; fields={2}",
                         _language, String.Join(",", _sources.Select(Function(source) CleanLabel(source.Name) & "@" & source.Priority)), details.Count)
            For Each line In details
                logger.Trace("[Movie Merge Preview] {0}", line)
            Next
        Catch ex As Exception
            logger.Warn("[Movie Merge Preview] Comparison failed: {0}", ex.GetType().Name)
        End Try
    End Sub

    Friend Function Describe(actual As Movie) As List(Of String)
        Dim lines As New List(Of String)
        For Each decision In _decisions
            Dim merged = decision.Read(actual)
            If merged.Size = 0 AndAlso decision.Stored.Size = 0 AndAlso decision.Candidates.Length = 0 Then Continue For
            Dim matches As New List(Of String)
            If merged.Size > 0 AndAlso Same(merged, decision.Stored) Then matches.Add("library")
            For Each candidate In decision.Candidates
                If Same(merged, candidate.Value) OrElse
                    (merged.Size > 0 AndAlso candidate.Normalized.HasValue AndAlso Same(merged, candidate.Normalized.Value)) Then matches.Add(Label(candidate))
            Next
            Dim legacy = If(merged.Size = 0, "empty", If(matches.Count > 0, String.Join(",", matches), "derived-or-normalized"))
            Dim proposed = If(decision.Pick Is Nothing, If(decision.Stored.Size > 0, "library", "empty"), Label(decision.Pick))
            Dim proposedValue = If(decision.Pick Is Nothing, decision.Stored, decision.Pick.Value)
            Dim comparison = If(decision.Reason = "not-requested" OrElse decision.Reason = "disabled", "skipped",
                                If(Same(merged, proposedValue), "same", "different"))
            Dim reason = decision.Reason
            If comparison = "different" AndAlso If(decision.Pick?.Normalized.HasValue, False) AndAlso Same(merged, decision.Pick.Normalized.Value) Then
                comparison = "normalized"
                reason = If(decision.Field = "Studios", "studio-mapping-filter-order-limit", "configured-trailer-format")
            ElseIf decision.Field = "rating.default" AndAlso comparison = "different" AndAlso merged.Size = 0 AndAlso
                   _ratingsEnabled AndAlso Not _ratingsLocked AndAlso HasNamedRatingCandidate() Then
                proposed = "empty"
                comparison = "artifact"
                reason = "legacy-unattributed-rating-replaced"
            End If
            Dim evidence = String.Join(",", decision.Candidates.Select(
                Function(item) Label(item) & "[" & item.Language & ";size=" & item.Value.Size &
                    If(item.Value.Truncated, ";partial", "") & "]"))
            lines.Add($"field={decision.Field}; reason={reason}; locked={decision.Locked}; distinct={decision.DistinctValues}; " &
                      $"legacy={legacy}; proposed={proposed}; comparison={comparison}; candidates={evidence}")
        Next
        Dim actualDefault = actual.Ratings.GetDefaultRating()?.Type
        If actual.RatingsSpecified OrElse _decisions.Any(Function(d) d.Field.StartsWith("rating.", StringComparison.Ordinal)) Then
            Dim proposedDefault = _storedDefaultRating
            If _ratingsEnabled AndAlso Not _ratingsLocked Then
                If proposedDefault = "default" AndAlso HasNamedRatingCandidate() Then proposedDefault = Nothing
                Dim configured = _decisions.FirstOrDefault(Function(d) d.Field = "rating." & CleanLabel(_defaultRatingType))
                If configured IsNot Nothing AndAlso (configured.Pick IsNot Nothing OrElse configured.Stored.Size > 0) Then
                    proposedDefault = _defaultRatingType
                End If
            End If
            Dim comparison = If(Not _ratingsEnabled, "skipped", If(String.Equals(actualDefault, proposedDefault, StringComparison.Ordinal), "same", "different"))
            Dim marked = String.Join(",", actual.Ratings.Items.Where(Function(rating) rating.IsDefault).
                Select(Function(rating) RatingLabel(rating.Type)).OrderBy(Function(key) key, StringComparer.Ordinal))
            lines.Add($"field=rating-designation; locked={_ratingsLocked}; legacy={RatingLabel(actualDefault)}; " &
                      $"proposed={RatingLabel(proposedDefault)}; comparison={comparison}; legacyMarked={marked}")
        End If
        Return lines
    End Function

    Private Function HasNamedRatingCandidate() As Boolean
        Return _decisions.Any(Function(d) d.Field.StartsWith("rating.", StringComparison.Ordinal) AndAlso d.Field <> "rating.default" AndAlso d.Pick IsNot Nothing)
    End Function

    Private Shared Function RatingLabel(value As String) As String
        Return If(String.IsNullOrEmpty(value), "empty", CleanLabel(value))
    End Function

    Private Shared Function NormalizedStudios(movie As Movie, settings As Settings) As Sample
        ' Reproduce the legacy projection without teaching the mapping or saving it.
        Dim mappings = APIXML.StudioMapping.Mappings
        Dim studios = movie.Studios.Select(
            Function(input)
                Dim match = mappings.FirstOrDefault(Function(mapping) mapping.Input = input)
                Return If(match Is Nothing, input, match.MappedTo)
            End Function).Distinct().OrderBy(Function(studio) studio).ToList()
        If settings.MovieScraperStudioWithImgOnly Then
            studios.RemoveAll(Function(studio) Not APIXML.StudioIcons.ContainsKey(studio.ToLower()))
        End If
        Return Rows(If(settings.MovieScraperStudioLimit > 0, studios.Take(settings.MovieScraperStudioLimit), studios))
    End Function

    Private Function LanguageFit(label As String) As Integer
        Dim target = _language.Split("-"c, "_"c)(0)
        If target.Length = 0 OrElse label = "n/a" Then Return 1
        If Not label.StartsWith("returned:", StringComparison.Ordinal) Then Return 1
        Dim language = label.Substring("returned:".Length)
        If String.Equals(_language.Replace("_", "-"), language.Replace("_", "-"), StringComparison.OrdinalIgnoreCase) Then Return 3
        Return If(String.Equals(target, language.Split("-"c, "_"c)(0), StringComparison.OrdinalIgnoreCase), 2, 0)
    End Function

    Private Shared Function FieldLanguage(movie As Movie, field As String) As String
        Select Case field
            Case "Title", "Plot", "Outline", "Tagline", "Genres"
                Dim label As String = Nothing
                If If(movie.ScrapedFieldLanguages?.TryGetValue(field, label), False) Then Return CleanLabel(label)
                Return "unknown"
            Case Else
                Return "n/a"
        End Select
    End Function

    Private Shared Function RatingValue(rating As RatingDetails) As Sample
        If rating Is Nothing OrElse Not rating.ValueSpecified Then Return Nothing
        Return New Sample With {
            .Key = Encode({rating.Value.ToString("R", CultureInfo.InvariantCulture), rating.Max.ToString(CultureInfo.InvariantCulture),
                           rating.Votes.ToString(CultureInfo.InvariantCulture)}),
            .Size = 1 + If(rating.MaxSpecified, 1, 0) + If(rating.VotesSpecified, 1, 0)
        }
    End Function

    Private Shared Function Rows(values As IEnumerable(Of String)) As Sample
        Dim nonempty = values.Where(Function(value) Not String.IsNullOrWhiteSpace(value)).ToArray()
        Return New Sample With {.Key = Encode(nonempty), .Size = nonempty.Length}
    End Function

    Private Shared Function Text(value As String, Optional checkTruncation As Boolean = False) As Sample
        If String.IsNullOrWhiteSpace(value) Then Return Nothing
        Return New Sample With {.Key = value, .Size = value.Trim().Length,
                                .Truncated = checkTruncation AndAlso (value.TrimEnd().EndsWith("…", StringComparison.Ordinal) OrElse
                                                                  value.TrimEnd().EndsWith("...", StringComparison.Ordinal))}
    End Function

    Private Shared Function Same(first As Sample, second As Sample) As Boolean
        Return (first.Size = 0 AndAlso second.Size = 0) OrElse
               (first.Size > 0 AndAlso second.Size > 0 AndAlso String.Equals(first.Key, second.Key, StringComparison.Ordinal))
    End Function

    Private Shared Function Encode(values As IEnumerable(Of String)) As String
        Return String.Concat(values.Select(Function(value) If(value, "").Length.ToString(CultureInfo.InvariantCulture) & ":" & value))
    End Function

    Private Shared Function CleanLabel(value As String) As String
        If String.IsNullOrEmpty(value) Then Return String.Empty
        Return Regex.Replace(value.Substring(0, Math.Min(value.Length, 80)), "[^\w .:/-]", "_")
    End Function

    Private Shared Function Label(item As Evidence) As String
        Return item.Source & "@" & item.Priority.ToString(CultureInfo.InvariantCulture)
    End Function
End Class
