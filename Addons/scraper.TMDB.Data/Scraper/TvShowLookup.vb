Imports EmberAPI
Imports System.Globalization
Imports System.Threading
Imports TMDbLib.Client
Imports TMDbLib.Objects.Find
Imports TMDbLib.Objects.TvShows

Friend NotInheritable Class TvShowLookup
    Private Sub New()
    End Sub

    Friend Shared Async Function GetAsync(client As TMDbClient, tmdbId As Integer, methods As TvShowMethods,
                                          identity As MediaContainers.UniqueidContainer, token As CancellationToken,
                                          Optional language As String = Nothing) As Task(Of TvShow)
        Dim show = Await client.GetTvShowAsync(tmdbId, methods, language:=language, cancellationToken:=token).ConfigureAwait(False)
        ' TMDbLib returns Nothing for a missing resource. Transport errors propagate to the caller.
        If identity Is Nothing OrElse tmdbId <= 0 Then Return show
        If show IsNot Nothing Then Return If(show.Id = tmdbId, show, Nothing)

        Return Await FindVerifiedAsync(client, tmdbId, methods, identity, token, language).ConfigureAwait(False)
    End Function

    Friend Shared Async Function FindVerifiedAsync(client As TMDbClient, excludedId As Integer, methods As TvShowMethods,
                                                    identity As MediaContainers.UniqueidContainer, token As CancellationToken,
                                                    Optional language As String = Nothing) As Task(Of TvShow)
        Dim imdbId = identity.IMDbId
        Dim tvdbId = If(identity.TVDbId > 0, identity.TVDbId.ToString(CultureInfo.InvariantCulture), String.Empty)
        Dim candidates As New HashSet(Of Integer)
        If tvdbId.Length > 0 Then
            candidates.UnionWith(Await FindSeriesIdsAsync(client, FindExternalSource.TvDb, tvdbId, token, language).ConfigureAwait(False))
        End If
        If imdbId.Length > 0 Then
            candidates.UnionWith(Await FindSeriesIdsAsync(client, FindExternalSource.Imdb, imdbId, token, language).ConfigureAwait(False))
        End If
        If candidates.Count <> 1 OrElse candidates.Contains(excludedId) Then Return Nothing

        Dim replacementId = candidates.Single()
        Dim replacement = Await client.GetTvShowAsync(replacementId, methods Or TvShowMethods.ExternalIds, language:=language, cancellationToken:=token).ConfigureAwait(False)
        If replacement Is Nothing OrElse replacement.Id <> replacementId OrElse replacement.ExternalIds Is Nothing Then Return Nothing

        Dim replacementImdbId = If(replacement.ExternalIds.ImdbId, String.Empty)
        Dim replacementTvdbId = If(replacement.ExternalIds.TvdbId, String.Empty)
        Dim imdbMatches = imdbId.Length > 0 AndAlso String.Equals(imdbId, replacementImdbId, StringComparison.OrdinalIgnoreCase)
        Dim tvdbMatches = tvdbId.Length > 0 AndAlso String.Equals(tvdbId, replacementTvdbId, StringComparison.Ordinal)
        If (imdbId.Length > 0 AndAlso replacementImdbId.Length > 0 AndAlso Not imdbMatches) OrElse
            (tvdbId.Length > 0 AndAlso replacementTvdbId.Length > 0 AndAlso Not tvdbMatches) Then Return Nothing

        Return If(imdbMatches OrElse tvdbMatches, replacement, Nothing)
    End Function

    Private Shared Async Function FindSeriesIdsAsync(client As TMDbClient, source As FindExternalSource, externalId As String,
                                                     token As CancellationToken, language As String) As Task(Of IEnumerable(Of Integer))
        Dim result = Await client.FindAsync(source, externalId, language, token).ConfigureAwait(False)
        Return If(result?.TvResults?.Where(Function(show) show IsNot Nothing AndAlso show.Id > 0).
                  Select(Function(show) show.Id), Enumerable.Empty(Of Integer)())
    End Function
End Class
