Imports System.Globalization
Imports System.Text.RegularExpressions
Imports EmberAPI.MediaContainers
Imports NLog

Friend NotInheritable Class TVSeasonMergePreview
    Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()

    Friend Structure Candidate
        Public Source As String
        Public Value As String
        Public Language As String
        Public Identity As String
        Public Complete As Boolean
    End Structure

    Friend NotInheritable Class TextEvaluation
        Friend Status As String = "evaluated"
        Friend ReadOnly Reasons As New Dictionary(Of String, Integer)(StringComparer.Ordinal)

        Friend Sub Record(field As String, reason As String)
            If field <> "Title" AndAlso field <> "Plot" Then Return
            Dim count As Integer
            Reasons.TryGetValue(reason, count)
            Reasons(reason) = count + 1
        End Sub

        Friend Function FormatReasons() As String
            Return String.Join(",", Reasons.OrderBy(Function(entry) entry.Key, StringComparer.Ordinal).
                Select(Function(entry) entry.Key & ":" & entry.Value))
        End Function
    End Class

    Friend Shared Sub LogEvaluation(kind As String, status As String, candidates As Integer, Optional replacements As Integer = 0,
                                    Optional reasons As String = "", Optional unavailableProviders As Integer = 0)
        Dim unavailable = If(unavailableProviders > 0, "; unavailable-providers=" & unavailableProviders, String.Empty)
        logger.Trace("[TV {0} Merge Evaluation] result={1}; candidates={2}; replacements={3}; reasons={4}{5}",
            kind, status, candidates, replacements, reasons, unavailable)
    End Sub

    Friend Shared Function ApplicationSkip(textRequested As Boolean, identityConfirmed As Boolean) As String
        If Not Master.eSettings.TVChildScraperApplyVerifiedMerge Then Return "skipped-setting-off"
        If Not textRequested Then Return "skipped-no-text-fields"
        If Not identityConfirmed Then Return "skipped-unconfirmed-library-identity"
        Return String.Empty
    End Function

    Friend Shared Function HasLibraryIdentity(item As Database.DBElement) As Boolean
        Dim show = item.TVShow?.UniqueIDs
        Dim season = item.TVSeason
        Return show IsNot Nothing AndAlso (show.TMDbId > 0 OrElse show.TVDbId > 0 OrElse
            Regex.IsMatch(If(show.IMDbId, ""), "\Att[0-9]{7,}\z", RegexOptions.IgnoreCase)) AndAlso
            season IsNot Nothing AndAlso season.Season >= 0 AndAlso (season.UniqueIDs.TMDbId > 0 OrElse season.UniqueIDs.TVDbId > 0)
    End Function

    Friend Shared Function LogComparison(stored As Database.DBElement, actual As SeasonDetails, options As Structures.ScrapeOptions,
                                         sources As List(Of (Name As String, Priority As Integer, Season As SeasonDetails))) As Boolean
        Try
            Dim lines = Describe(stored, actual, options, Master.eSettings, sources)
            For Each line In lines
                logger.Trace("[TV Season Merge Preview] {0}", line)
            Next
            Dim compared = lines.Any(Function(line) line.StartsWith("field=", StringComparison.Ordinal))
            If compared Then
                logger.Trace("[TV Season Merge Preview] season={0} decisions={1} differing={2}", stored.TVSeason.Season,
                    lines.Length, lines.Count(Function(line) line.Contains("comparison=different")))
            End If
            Return compared
        Catch ex As Exception
            logger.Warn("[TV Season Merge Preview] Comparison failed: {0}", ex.GetType().Name)
            Return False
        End Try
    End Function

    Friend Shared Function Describe(stored As Database.DBElement, actual As SeasonDetails, options As Structures.ScrapeOptions,
                                    settings As Settings,
                                    sources As List(Of (Name As String, Priority As Integer, Season As SeasonDetails))) As String()
        Return Evaluate(stored, actual, options, settings, sources, Nothing)
    End Function

    Friend Shared Sub ApplyVerifiedText(stored As Database.DBElement, actual As SeasonDetails, options As Structures.ScrapeOptions,
                                        sources As List(Of (Name As String, Priority As Integer, Season As SeasonDetails)))
        If actual.Season <> stored.TVSeason.Season OrElse
            NFO.TVChildIdEvidence(stored.TVSeason.UniqueIDs, actual.UniqueIDs) <> "id-match" Then
            LogEvaluation("Season", "skipped-merged-identity", sources.Count)
            Return
        End If
        Try
            Dim evaluation As New TextEvaluation
            Dim changes As New List(Of (Field As String, Value As String, Provider As String, Reason As String))
            Evaluate(stored, actual, options, Master.eSettings, sources, Sub(field, value, provider, reason) changes.Add((field, value, provider, reason)), evaluation)
            For Each change In changes
                If change.Field = "Title" Then actual.Title = change.Value
                If change.Field = "Plot" Then actual.Plot = change.Value
                logger.Trace("[TV Season Verified Merge] field={0}; source={1}; reason={2}", change.Field, change.Provider, change.Reason)
            Next
            LogEvaluation("Season", evaluation.Status, sources.Count, changes.Count, evaluation.FormatReasons())
        Catch ex As Exception
            LogEvaluation("Season", "failed", sources.Count)
            logger.Warn("[TV Season Verified Merge] Evaluation failed: {0}", ex.GetType().Name)
        End Try
    End Sub

    Private Shared Function Evaluate(stored As Database.DBElement, actual As SeasonDetails, options As Structures.ScrapeOptions,
                                     settings As Settings, sources As List(Of (Name As String, Priority As Integer, Season As SeasonDetails)),
                                     onReplacement As Action(Of String, String, String, String),
                                     Optional evaluation As TextEvaluation = Nothing) As String()
        If Not HasLibraryIdentity(stored) Then
            If evaluation IsNot Nothing Then evaluation.Status = "skipped-unconfirmed-library-identity"
            Return {"skipped=unconfirmed-library-identity"}
        End If
        Dim candidates = sources.OrderBy(Function(source) source.Priority).ThenBy(Function(source) source.Name, StringComparer.Ordinal).
            Select(Function(source) (Name:=Token(source.Name) & "@" & source.Priority, Season:=source.Season,
                                     Identity:=IdentityEvidence(stored, source.Season))).ToArray()
        Dim confirmed = candidates.Where(Function(candidate) candidate.Identity = "confirmed").ToArray()
        Dim conflict = candidates.Any(Function(candidate) candidate.Identity = "conflict")
        If confirmed.Length = 0 Then
            If evaluation IsNot Nothing Then evaluation.Status = If(conflict, "skipped-identity-conflict", "skipped-unconfirmed-provider-identity")
            Return {"skipped=" & If(conflict, "identity-conflict", "unconfirmed-provider-identity") & "; providers=" &
                String.Join(",", candidates.Select(Function(candidate) candidate.Name & "[" & candidate.Identity & "]"))}
        End If
        conflict = conflict OrElse confirmed.SelectMany(
            Function(left, index) confirmed.Skip(index + 1).Select(
                Function(right) NFO.TVChildIdEvidence(left.Season.UniqueIDs, right.Season.UniqueIDs) = "id-conflict" OrElse
                    NFO.TVChildIdEvidence(left.Season.ScrapedParentIds, right.Season.ScrapedParentIds) = "id-conflict")).Any(Function(value) value)
        Dim language = If(stored.Language, "").Split("-"c)(0)
        Dim library = stored.TVSeason
        Dim fields = {
            (Name:="Title", Stored:=library.Title, Legacy:=actual.Title, Read:=CType(Function(s) s.Title, Func(Of SeasonDetails, String)),
             Requested:=options.bSeasonTitle, Enabled:=settings.TVScraperSeasonTitle, Locked:=settings.TVLockSeasonTitle),
            (Name:="Plot", Stored:=library.Plot, Legacy:=actual.Plot, Read:=CType(Function(s) s.Plot, Func(Of SeasonDetails, String)),
             Requested:=options.bSeasonPlot, Enabled:=settings.TVScraperSeasonPlot, Locked:=settings.TVLockSeasonPlot),
            (Name:="Aired", Stored:=library.Aired, Legacy:=actual.Aired, Read:=CType(Function(s) s.Aired, Func(Of SeasonDetails, String)),
             Requested:=options.bSeasonAired, Enabled:=settings.TVScraperEpisodeAired, Locked:=settings.TVLockEpisodeAired)
        }
        Return fields.Select(
            Function(field)
                Dim values = candidates.Select(
                    Function(source)
                        Dim evidence As String = Nothing
                        source.Season.ScrapedFieldLanguages?.TryGetValue(field.Name, evidence)
                        Dim value = field.Read(source.Season)
                        Return New Candidate With {.Source = source.Name, .Value = value, .Language = Token(evidence),
                            .Identity = source.Identity, .Complete = IsComplete(field.Name, value)}
                    End Function).ToArray()
                Return CompareField(field.Name, field.Stored, field.Legacy, field.Requested, field.Enabled, field.Locked,
                                    language, conflict, values, onReplacement, evaluation)
            End Function).ToArray()
    End Function

    Private Shared Function IdentityEvidence(stored As Database.DBElement, season As SeasonDetails) As String
        Dim parent = If(season.ScrapedParentIds Is Nothing, "no-shared-id", NFO.TVChildIdEvidence(stored.TVShow.UniqueIDs, season.ScrapedParentIds))
        Dim child = NFO.TVChildIdEvidence(stored.TVSeason.UniqueIDs, season.UniqueIDs)
        If parent = "id-conflict" OrElse child = "id-conflict" OrElse
            (season.SeasonSpecified AndAlso season.Season <> stored.TVSeason.Season) Then Return "conflict"
        If parent = "id-match" AndAlso child = "id-match" AndAlso season.Season = stored.TVSeason.Season Then Return "confirmed"
        Return "unverified"
    End Function

    Friend Shared Function CompareField(field As String, stored As String, legacy As String, requested As Boolean, enabled As Boolean,
                                         locked As Boolean, language As String, conflict As Boolean, candidates As Candidate(),
                                         Optional onReplacement As Action(Of String, String, String, String) = Nothing,
                                         Optional evaluation As TextEvaluation = Nothing) As String
        Dim before = If(stored, "")
        Dim current = If(legacy, "")
        Dim origins = candidates.Where(Function(candidate) SameText(candidate.Value, current) AndAlso current.Length > 0).ToArray()
        Dim origin = String.Join(",", origins.Select(Function(candidate) candidate.Source))
        If SameText(before, current) AndAlso current.Length > 0 Then origin = If(origin.Length > 0, "library," & origin, "library")
        If origin.Length = 0 Then origin = If(current.Length > 0, "unattributed", "empty")
        Dim proposed = current
        Dim provider = origin
        Dim reason = "provider-priority"

        If locked Then
            reason = "locked"
        ElseIf Not requested OrElse Not enabled Then
            reason = If(requested, "disabled", "not-requested")
        ElseIf conflict Then
            reason = "identity-conflict"
        ElseIf String.IsNullOrWhiteSpace(current) OrElse SameText(before, current) Then
            reason = "keep-legacy"
        ElseIf field <> "Aired" Then
            Dim originLanguage = VerifiedLanguage(origins)
            If originLanguage.Length = 0 Then
                reason = "uncertain-language"
            Else
                For Each candidate In candidates
                    If candidate.Identity <> "confirmed" OrElse Not candidate.Complete OrElse SameText(current, candidate.Value) Then Continue For
                    Dim matching = candidates.Where(Function(other) SameText(other.Value, candidate.Value))
                    If language.Length = 0 OrElse Not String.Equals(VerifiedLanguage(matching), language, StringComparison.OrdinalIgnoreCase) Then Continue For
                    If Not String.Equals(originLanguage, language, StringComparison.OrdinalIgnoreCase) Then
                        reason = "language"
                    ElseIf field = "Plot" AndAlso Not IsComplete(field, current) AndAlso TVShowMergePreview.ExtendsText(current, candidate.Value) Then
                        reason = "completeness"
                    Else
                        Continue For
                    End If
                    proposed = candidate.Value
                    provider = candidate.Source
                    onReplacement?.Invoke(field, proposed, provider, reason)
                    Exit For
                Next
            End If
        End If
        evaluation?.Record(field, reason)
        Dim comparison = If(String.Equals(proposed, current, StringComparison.Ordinal), "same",
            If(SameText(proposed, current), "normalized", "different"))
        Return String.Format(CultureInfo.InvariantCulture,
            "field={0}; lock={1}; legacy={2}; proposed={3}; reason={4}; comparison={5}; candidates={6}",
            field, locked, origin, provider, reason, comparison, String.Join(",", candidates.Select(
                Function(candidate) String.Format(CultureInfo.InvariantCulture, "{0}[{1};{2};complete={3}]",
                    candidate.Source, candidate.Identity, candidate.Language, candidate.Complete))))
    End Function

    Private Shared Function VerifiedLanguage(candidates As IEnumerable(Of Candidate)) As String
        Dim labels = candidates.Select(Function(candidate) If(candidate.Identity = "confirmed",
            TVShowMergePreview.ReturnedLanguage(candidate.Language), "")).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToArray()
        Return If(labels.Length = 1, labels.FirstOrDefault(), "")
    End Function

    Friend Shared Function IsComplete(field As String, value As String, Optional seasonTitle As Boolean = True) As Boolean
        If String.IsNullOrWhiteSpace(value) Then Return False
        Select Case field
            Case "Aired"
                Return Date.TryParseExact(value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, Nothing)
            Case "Title"
                If seasonTitle AndAlso String.IsNullOrEmpty(StringUtils.FilterSeasonTitle(value)) Then Return False
        End Select
        Dim text = value.Trim()
        Return Not (text.EndsWith("...", StringComparison.Ordinal) OrElse text.EndsWith("…", StringComparison.Ordinal))
    End Function

    Private Shared Function SameText(left As String, right As String) As Boolean
        Return String.Equals(TVShowMergePreview.Normalized(left), TVShowMergePreview.Normalized(right), StringComparison.Ordinal)
    End Function

    Friend Shared Function Token(value As String) As String
        Return If(String.IsNullOrWhiteSpace(value), "unknown", Regex.Replace(value, "[^a-zA-Z0-9_.:-]", "_"))
    End Function
End Class
