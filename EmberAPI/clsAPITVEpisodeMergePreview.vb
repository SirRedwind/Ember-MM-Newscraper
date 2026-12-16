Imports System.Globalization
Imports System.Text.RegularExpressions
Imports EmberAPI.MediaContainers
Imports NLog

Friend NotInheritable Class TVEpisodeMergePreview
    Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()

    Friend Shared Function HasLibraryIdentity(item As Database.DBElement) As Boolean
        Return HasScopedId(item.TVShow?.UniqueIDs) AndAlso HasScopedId(item.TVEpisode?.UniqueIDs)
    End Function

    Private Shared Function HasScopedId(ids As UniqueidContainer) As Boolean
        Return ids IsNot Nothing AndAlso (ids.TMDbId > 0 OrElse ids.TVDbId > 0 OrElse
            Regex.IsMatch(If(ids.IMDbId, ""), "\Att[0-9]{7,}\z", RegexOptions.IgnoreCase))
    End Function

    Friend Shared Function LogComparison(stored As Database.DBElement, actual As EpisodeDetails, options As Structures.ScrapeOptions,
                                         sources As List(Of (Name As String, Priority As Integer, Episode As EpisodeDetails))) As Boolean
        Try
            Dim lines = Describe(stored, actual, options, Master.eSettings, sources)
            For Each line In lines
                logger.Trace("[TV Episode Merge Preview] {0}", line)
            Next
            Dim decisions = lines.Count(Function(line) line.StartsWith("field=", StringComparison.Ordinal))
            If decisions > 0 Then
                logger.Trace("[TV Episode Merge Preview] ordering={0} decisions={1} differing={2}", stored.Ordering,
                    decisions, lines.Count(Function(line) line.Contains("comparison=different")))
            End If
            Return decisions > 0
        Catch ex As Exception
            logger.Warn("[TV Episode Merge Preview] Comparison failed: {0}", ex.GetType().Name)
            Return False
        End Try
    End Function

    Friend Shared Function Describe(stored As Database.DBElement, actual As EpisodeDetails, options As Structures.ScrapeOptions,
                                    settings As Settings,
                                    sources As List(Of (Name As String, Priority As Integer, Episode As EpisodeDetails))) As String()
        Return Evaluate(stored, actual, options, settings, sources, Nothing)
    End Function

    Friend Shared Sub ApplyVerifiedText(stored As Database.DBElement, actual As EpisodeDetails, options As Structures.ScrapeOptions,
                                        sources As List(Of (Name As String, Priority As Integer, Episode As EpisodeDetails)),
                                        unavailableProviders As Integer)
        Dim library = stored.TVEpisode
        If library.Season <> actual.Season OrElse library.Episode <> actual.Episode OrElse library.SubEpisode <> actual.SubEpisode OrElse
            NFO.TVChildIdEvidence(library.UniqueIDs, actual.UniqueIDs) <> "id-match" OrElse
            (stored.Ordering = Enums.EpisodeOrdering.DayOfYear AndAlso library.Aired <> actual.Aired) Then
            TVSeasonMergePreview.LogEvaluation("Episode", "skipped-merged-identity", sources.Count, unavailableProviders:=unavailableProviders)
            Return
        End If
        Try
            Dim evaluation As New TVSeasonMergePreview.TextEvaluation
            Dim changes As New List(Of (Field As String, Value As String, Provider As String, Reason As String))
            Evaluate(stored, actual, options, Master.eSettings, sources, Sub(field, value, provider, reason) changes.Add((field, value, provider, reason)), evaluation)
            For Each change In changes
                SetVerifiedText(actual, change.Field, change.Value)
                logger.Trace("[TV Episode Verified Merge] field={0}; source={1}; reason={2}", change.Field, change.Provider, change.Reason)
            Next
            TVSeasonMergePreview.LogEvaluation("Episode", evaluation.Status, sources.Count, changes.Count, evaluation.FormatReasons(), unavailableProviders)
        Catch ex As Exception
            TVSeasonMergePreview.LogEvaluation("Episode", "failed", sources.Count, unavailableProviders:=unavailableProviders)
            logger.Warn("[TV Episode Verified Merge] Evaluation failed: {0}", ex.GetType().Name)
        End Try
    End Sub

    Private Shared Sub SetVerifiedText(episode As EpisodeDetails, field As String, value As String)
        Select Case field
            Case "Title"
                episode.Title = value
            Case "Plot"
                episode.Plot = value
        End Select
    End Sub

    Private Shared Function Evaluate(stored As Database.DBElement, actual As EpisodeDetails, options As Structures.ScrapeOptions,
                                     settings As Settings, sources As List(Of (Name As String, Priority As Integer, Episode As EpisodeDetails)),
                                     onReplacement As Action(Of String, String, String, String),
                                     Optional evaluation As TVSeasonMergePreview.TextEvaluation = Nothing,
                                     Optional catalogParent As Func(Of EpisodeDetails, UniqueidContainer) = Nothing,
                                     Optional uniqueCatalogDate As Boolean = False) As String()
        If Not HasLibraryIdentity(stored) Then
            If evaluation IsNot Nothing Then evaluation.Status = "skipped-unconfirmed-library-identity"
            Return {"skipped=unconfirmed-library-identity"}
        End If
        Dim candidates = sources.OrderBy(Function(source) source.Priority).ThenBy(Function(source) source.Name, StringComparer.Ordinal).
            Select(Function(source)
                       Dim parent = If(source.Episode.ScrapedParentIds, catalogParent?.Invoke(source.Episode))
                       Return (Source:=TVSeasonMergePreview.Token(source.Name) & "@" & source.Priority, Episode:=source.Episode,
                               ParentIds:=parent, Evidence:=IdentityEvidence(stored, source.Episode, parent, uniqueCatalogDate))
                   End Function).ToArray()
        Dim identities = "ordering=" & stored.Ordering.ToString() & "; providers=" &
            String.Join(",", candidates.Select(Function(candidate) candidate.Source & "[" & candidate.Evidence.State &
                ";" & candidate.Evidence.Mapping & "]"))
        Dim confirmed = candidates.Where(Function(candidate) candidate.Evidence.State = "confirmed").ToArray()
        Dim conflict = candidates.Any(Function(candidate) candidate.Evidence.State = "conflict")
        If confirmed.Length = 0 Then
            If evaluation IsNot Nothing Then evaluation.Status = If(conflict, "skipped-identity-conflict", "skipped-unconfirmed-provider-identity")
            Return {"skipped=" & If(conflict, "identity-conflict", "unconfirmed-provider-identity") & "; " & identities}
        End If
        conflict = conflict OrElse confirmed.SelectMany(Function(left, index) confirmed.Skip(index + 1).Select(
            Function(right) NFO.TVChildIdEvidence(left.Episode.UniqueIDs, right.Episode.UniqueIDs) = "id-conflict" OrElse
                NFO.TVChildIdEvidence(left.ParentIds, right.ParentIds) = "id-conflict")).Any(Function(value) value)

        Dim library = stored.TVEpisode
        Dim language = If(stored.Language, "").Split("-"c)(0)
        Dim fields = {
            (Name:="Title", Stored:=library.Title, Legacy:=actual.Title, Read:=CType(Function(value) value.Title, Func(Of EpisodeDetails, String)),
             Requested:=options.bEpisodeTitle, Enabled:=settings.TVScraperEpisodeTitle, Locked:=settings.TVLockEpisodeTitle),
            (Name:="Plot", Stored:=library.Plot, Legacy:=actual.Plot, Read:=CType(Function(value) value.Plot, Func(Of EpisodeDetails, String)),
             Requested:=options.bEpisodePlot, Enabled:=settings.TVScraperEpisodePlot, Locked:=settings.TVLockEpisodePlot),
            (Name:="Aired", Stored:=library.Aired, Legacy:=actual.Aired, Read:=CType(Function(value) value.Aired, Func(Of EpisodeDetails, String)),
             Requested:=options.bEpisodeAired, Enabled:=settings.TVScraperEpisodeAired, Locked:=settings.TVLockEpisodeAired)
        }
        Return fields.Select(
            Function(field)
                Dim values = candidates.Select(
                    Function(source)
                        Dim evidence As String = Nothing
                        source.Episode.ScrapedFieldLanguages?.TryGetValue(field.Name, evidence)
                        Dim value = field.Read(source.Episode)
                        Return New TVSeasonMergePreview.Candidate With {.Source = source.Source, .Value = value,
                            .Language = TVSeasonMergePreview.Token(evidence), .Identity = source.Evidence.State,
                            .Complete = TVSeasonMergePreview.IsComplete(field.Name, value, seasonTitle:=False)}
                    End Function).ToArray()
                Return TVSeasonMergePreview.CompareField(field.Name, field.Stored, field.Legacy, field.Requested, field.Enabled,
                    field.Locked, language, conflict, values, onReplacement, evaluation)
            End Function).Prepend(identities).ToArray()
    End Function

    Private Shared Function IdentityEvidence(stored As Database.DBElement, episode As EpisodeDetails, parentIds As UniqueidContainer,
                                             uniqueCatalogDate As Boolean) As (State As String, Mapping As String)
        Dim parent = If(parentIds Is Nothing, "no-shared-id", NFO.TVChildIdEvidence(stored.TVShow.UniqueIDs, parentIds))
        Dim child = NFO.TVChildIdEvidence(stored.TVEpisode.UniqueIDs, episode.UniqueIDs)
        Dim mapping = OrderingEvidence(stored.TVEpisode, episode, stored.Ordering, uniqueCatalogDate)
        If parent = "id-conflict" OrElse child = "id-conflict" OrElse mapping = "coordinate-conflict" Then Return ("conflict", mapping)
        If parent <> "id-match" OrElse child <> "id-match" OrElse mapping = "unmapped" Then Return ("unverified", mapping)
        Return ("confirmed", mapping)
    End Function

    Private Shared Function OrderingEvidence(local As EpisodeDetails, episode As EpisodeDetails, ordering As Enums.EpisodeOrdering,
                                             uniqueCatalogDate As Boolean) As String
        Select Case ordering
            Case Enums.EpisodeOrdering.Standard
                If local.Season >= 0 AndAlso local.Episode >= 0 AndAlso episode.Season >= 0 AndAlso episode.Episode >= 0 Then
                    Return If(local.Season = episode.Season AndAlso local.Episode = episode.Episode, "aired", "coordinate-conflict")
                End If
            Case Enums.EpisodeOrdering.DVD
                If local.Season >= 0 AndAlso local.Episode >= 0 AndAlso episode.SeasonDVD >= 0 AndAlso episode.EpisodeDVD >= 0 AndAlso
                    Not Double.IsInfinity(episode.EpisodeDVD) Then
                    If local.Season <> episode.SeasonDVD Then Return "coordinate-conflict"
                    'The provider ID can confirm a fractional DVD entry. Never project it onto an integer row.
                    If Math.Truncate(episode.EpisodeDVD) <> episode.EpisodeDVD Then Return "dvd-fractional-id"
                    Return If(local.Episode = episode.EpisodeDVD, "dvd", "coordinate-conflict")
                End If
            Case Enums.EpisodeOrdering.Absolute
                If local.Episode >= 0 AndAlso episode.EpisodeAbsolute >= 0 Then
                    Return If(local.Season = 1 AndAlso local.Episode = episode.EpisodeAbsolute, "absolute", "coordinate-conflict")
                End If
        End Select

        Dim localDay As Date
        Dim returnedDay As Date
        If (Not episode.ConfirmedAirDateLookup AndAlso Not uniqueCatalogDate) OrElse
            Not Date.TryParseExact(local.Aired, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, localDay) OrElse
            Not Date.TryParseExact(If(episode.ScrapedAirDate, episode.Aired), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                                   DateTimeStyles.None, returnedDay) Then Return "unmapped"
        If localDay <> returnedDay Then Return "coordinate-conflict"
        If ordering = Enums.EpisodeOrdering.DayOfYear AndAlso
            ((local.Episode >= 0 AndAlso local.Episode <> localDay.DayOfYear) OrElse
             (local.Season >= 0 AndAlso local.Season <> localDay.Year)) Then Return "coordinate-conflict"
        If ordering = Enums.EpisodeOrdering.Standard OrElse ordering = Enums.EpisodeOrdering.DayOfYear OrElse
            ordering = Enums.EpisodeOrdering.DVD OrElse ordering = Enums.EpisodeOrdering.Absolute Then Return "air-date"
        Return "unmapped"
    End Function

    Friend NotInheritable Class WholeShowEvaluation
        Private ReadOnly _libraryShow As New TVShow()
        Private ReadOnly _catalog As New Dictionary(Of EpisodeDetails, (Name As String, Priority As Integer, Parent As UniqueidContainer))
        Private ReadOnly _totals As New TVSeasonMergePreview.TextEvaluation
        Private ReadOnly _apply As Boolean
        Private ReadOnly _cancellationPending As Func(Of Boolean)
        Private ReadOnly _pending As New List(Of (Episode As EpisodeDetails, Field As String, Value As String))
        Private _evaluated As Integer
        Private _skipped As Integer
        Private _proposals As Integer

        Friend Sub New(stored As TVShow, sources As List(Of TVShow), apply As Boolean, cancellationPending As Func(Of Boolean))
            _apply = apply
            _cancellationPending = cancellationPending
            _libraryShow.UniqueIDs.AddRange(stored.UniqueIDs)
            For index = 0 To sources.Count - 1
                Dim show = sources(index)
                For Each episode In show.KnownEpisodes
                    If Not _catalog.ContainsKey(episode) Then _catalog.Add(episode, (show.Scrapersource, index + 1, show.UniqueIDs))
                Next
            Next
        End Sub

        Friend Function Capture(item As Database.DBElement) As Database.DBElement
            If Not item.FilenameSpecified OrElse If(_cancellationPending?.Invoke(), False) Then Return Nothing
            Dim episode = item.TVEpisode
            If Not HasScopedId(_libraryShow.UniqueIDs) OrElse Not HasScopedId(episode.UniqueIDs) Then
                Skip("unconfirmed-library-identity")
                Return Nothing
            End If
            Dim stored As New Database.DBElement(Enums.ContentType.TVEpisode) With {.TVShow = _libraryShow,
                .Ordering = item.Ordering, .Language = item.Language,
                .TVEpisode = New EpisodeDetails With {.Title = episode.Title, .Plot = episode.Plot, .Aired = episode.Aired,
                    .Season = episode.Season, .Episode = episode.Episode, .SubEpisode = episode.SubEpisode}}
            stored.TVEpisode.UniqueIDs.AddRange(episode.UniqueIDs)
            Return stored
        End Function

        Friend Sub Compare(stored As Database.DBElement, actual As EpisodeDetails, options As Structures.ScrapeOptions,
                           candidates As List(Of EpisodeDetails), uniqueCatalogDate As Boolean)
            If stored Is Nothing Then Return
            Try
                If NFO.TVChildIdEvidence(stored.TVEpisode.UniqueIDs, actual.UniqueIDs) <> "id-match" Then
                    Skip("merged-identity")
                    Return
                End If
                Dim sources = candidates.Select(Function(episode) (_catalog(episode).Name, _catalog(episode).Priority, episode)).ToList()
                Dim evaluation As New TVSeasonMergePreview.TextEvaluation
                Dim proposals As List(Of (Episode As EpisodeDetails, Field As String, Value As String)) = Nothing
                Dim propose As Action(Of String, String, String, String) = Nothing
                If _apply Then
                    proposals = New List(Of (Episode As EpisodeDetails, Field As String, Value As String))
                    propose = Sub(field, value, provider, reason) proposals.Add((actual, field, value))
                End If
                Evaluate(stored, actual, options, Master.eSettings, sources, propose, evaluation,
                         Function(episode) _catalog(episode).Parent, uniqueCatalogDate)
                If evaluation.Status <> "evaluated" Then
                    Skip(evaluation.Status)
                    Return
                End If
                _evaluated += 1
                For Each entry In evaluation.Reasons
                    Dim total As Integer
                    _totals.Reasons.TryGetValue(entry.Key, total)
                    _totals.Reasons(entry.Key) = total + entry.Value
                    If entry.Key = "language" OrElse entry.Key = "completeness" Then _proposals += entry.Value
                Next
                If proposals IsNot Nothing Then _pending.AddRange(proposals)
            Catch ex As Exception
                Skip("failed-" & ex.GetType().Name)
            End Try
        End Sub

        Friend Sub Skip(reason As String)
            _skipped += 1
            _totals.Record("Title", reason)
        End Sub

        Friend Sub Complete(actualShow As TVShow)
            If Not _apply Then
                logger.Trace("[TV Whole-Show Episode Merge Preview] evaluated={0}; skipped={1}; proposals={2}; replacements=0; reasons={3}",
                    _evaluated, _skipped, _proposals, _totals.FormatReasons())
                Return
            End If

            Dim outcome = "evaluated"
            Dim replacements As Integer
            If If(_cancellationPending?.Invoke(), False) Then
                outcome = "skipped-cancelled"
            ElseIf NFO.TVChildIdEvidence(_libraryShow.UniqueIDs, actualShow.UniqueIDs) <> "id-match" Then
                outcome = "skipped-merged-show-identity"
            Else
                For Each change In _pending
                    SetVerifiedText(change.Episode, change.Field, change.Value)
                Next
                replacements = _pending.Count
            End If
            logger.Trace("[TV Whole-Show Episode Merge Evaluation] result={0}; evaluated={1}; skipped={2}; proposals={3}; replacements={4}; reasons={5}",
                outcome, _evaluated, _skipped, _proposals, replacements, _totals.FormatReasons())
        End Sub
    End Class
End Class
