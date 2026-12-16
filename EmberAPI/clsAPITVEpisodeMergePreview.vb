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
                                        sources As List(Of (Name As String, Priority As Integer, Episode As EpisodeDetails)))
        Dim library = stored.TVEpisode
        If library.Season <> actual.Season OrElse library.Episode <> actual.Episode OrElse library.SubEpisode <> actual.SubEpisode OrElse
            NFO.TVChildIdEvidence(library.UniqueIDs, actual.UniqueIDs) <> "id-match" OrElse
            (stored.Ordering = Enums.EpisodeOrdering.DayOfYear AndAlso library.Aired <> actual.Aired) Then Return
        Try
            Dim changes As New List(Of (Field As String, Value As String, Provider As String, Reason As String))
            Evaluate(stored, actual, options, Master.eSettings, sources, Sub(field, value, provider, reason) changes.Add((field, value, provider, reason)))
            For Each change In changes
                If change.Field = "Title" Then actual.Title = change.Value
                If change.Field = "Plot" Then actual.Plot = change.Value
                logger.Trace("[TV Episode Verified Merge] field={0}; source={1}; reason={2}", change.Field, change.Provider, change.Reason)
            Next
        Catch ex As Exception
            logger.Warn("[TV Episode Verified Merge] Evaluation failed: {0}", ex.GetType().Name)
        End Try
    End Sub

    Private Shared Function Evaluate(stored As Database.DBElement, actual As EpisodeDetails, options As Structures.ScrapeOptions,
                                     settings As Settings, sources As List(Of (Name As String, Priority As Integer, Episode As EpisodeDetails)),
                                     onReplacement As Action(Of String, String, String, String)) As String()
        If Not HasLibraryIdentity(stored) Then Return {"skipped=unconfirmed-library-identity"}
        Dim candidates = sources.OrderBy(Function(source) source.Priority).ThenBy(Function(source) source.Name, StringComparer.Ordinal).
            Select(Function(source) (Source:=TVSeasonMergePreview.Token(source.Name) & "@" & source.Priority,
                                     Episode:=source.Episode, Evidence:=IdentityEvidence(stored, source.Episode))).ToArray()
        Dim identities = "ordering=" & stored.Ordering.ToString() & "; providers=" &
            String.Join(",", candidates.Select(Function(candidate) candidate.Source & "[" & candidate.Evidence.State &
                ";" & candidate.Evidence.Mapping & "]"))
        Dim confirmed = candidates.Where(Function(candidate) candidate.Evidence.State = "confirmed").ToArray()
        Dim conflict = candidates.Any(Function(candidate) candidate.Evidence.State = "conflict")
        If confirmed.Length = 0 Then
            Return {"skipped=" & If(conflict, "identity-conflict", "unconfirmed-provider-identity") & "; " & identities}
        End If
        conflict = conflict OrElse confirmed.SelectMany(Function(left, index) confirmed.Skip(index + 1).Select(
            Function(right) NFO.TVChildIdEvidence(left.Episode.UniqueIDs, right.Episode.UniqueIDs) = "id-conflict" OrElse
                NFO.TVChildIdEvidence(left.Episode.ScrapedParentIds, right.Episode.ScrapedParentIds) = "id-conflict")).Any(Function(value) value)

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
                    field.Locked, language, conflict, values, onReplacement)
            End Function).Prepend(identities).ToArray()
    End Function

    Private Shared Function IdentityEvidence(stored As Database.DBElement, episode As EpisodeDetails) As (State As String, Mapping As String)
        Dim parent = If(episode.ScrapedParentIds Is Nothing, "no-shared-id", NFO.TVChildIdEvidence(stored.TVShow.UniqueIDs, episode.ScrapedParentIds))
        Dim child = NFO.TVChildIdEvidence(stored.TVEpisode.UniqueIDs, episode.UniqueIDs)
        Dim mapping = OrderingEvidence(stored.TVEpisode, episode, stored.Ordering)
        If parent = "id-conflict" OrElse child = "id-conflict" OrElse mapping = "coordinate-conflict" Then Return ("conflict", mapping)
        If parent <> "id-match" OrElse child <> "id-match" OrElse mapping = "unmapped" Then Return ("unverified", mapping)
        Return ("confirmed", mapping)
    End Function

    Private Shared Function OrderingEvidence(local As EpisodeDetails, episode As EpisodeDetails, ordering As Enums.EpisodeOrdering) As String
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
        If Not episode.ConfirmedAirDateLookup OrElse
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
End Class
