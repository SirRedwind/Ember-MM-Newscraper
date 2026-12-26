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
Imports System.Net.Http
Imports System.Runtime.Serialization
Imports System.Runtime.Serialization.Json
Imports System.Threading

Namespace TVDBs

    ''' <summary>
    ''' Finds TV shows by name. TheTVDB's own name search returns no results any more, so TMDb finds the shows and
    ''' supplies their TVDB IDs. Everything else still comes from TheTVDB.
    ''' </summary>
    Friend NotInheritable Class TvShowSearch
        Private Const BaseAddress As String = "https://api.themoviedb.org/3/"
        Private Const DefaultTmdbKey As String = "44810eefccd9cb1fa1d57e7b0d67b08d"
        Private Const MaxResults As Integer = 10

        Private Shared ReadOnly Client As New HttpClient With {.Timeout = Timeout.InfiniteTimeSpan}
        Private Shared ReadOnly Logger As Logger = LogManager.GetCurrentClassLogger()
        Private Shared ReadOnly ImdbLookups As New SemaphoreSlim(1)

        ''' <param name="findByImdb">Returns the TVDB ID that belongs to an IMDb ID, or -1</param>
        Friend Shared Function Find(title As String, language As String, findByImdb As Func(Of String, Integer)) As SearchResults
            Dim privateKey = AdvancedSettings.GetSetting("APIKey", String.Empty, "scraper.Data.TMDB", Enums.ContentType.TV)
            Dim key = If(String.IsNullOrEmpty(privateKey), DefaultTmdbKey, privateKey)
            Return Find(title, language, findByImdb, TimeSpan.FromSeconds(20),
                        Async Function(query, token)
                            Dim url = String.Concat(BaseAddress, query, If(query.Contains("?"), "&", "?"), "api_key=", key)
                            Using response = Await Client.GetAsync(url, token).ConfigureAwait(False)
                                response.EnsureSuccessStatusCode()
                                Return Await response.Content.ReadAsByteArrayAsync().ConfigureAwait(False)
                            End Using
                        End Function)
        End Function

        Friend Shared Function Find(title As String, language As String, findByImdb As Func(Of String, Integer), timeLimit As TimeSpan,
                                    request As Func(Of String, CancellationToken, Task(Of Byte()))) As SearchResults
            If String.IsNullOrWhiteSpace(title) Then Return New SearchResults
            Try
                Using deadline As New CancellationTokenSource(timeLimit)
                    Return Task.Run(Function() FindAsync(title.Trim(), language, findByImdb, request, deadline.Token)).GetAwaiter().GetResult()
                End Using
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is OperationCanceledException OrElse TypeOf ex Is SerializationException
                'the exception text can hold the address with the API key
                Logger.Warn("TV show search for ""{0}"" failed ({1}).", title, ex.GetBaseException().GetType().Name)
                Return New SearchResults
            End Try
        End Function

        Private Shared Async Function FindAsync(title As String, language As String, findByImdb As Func(Of String, Integer),
                                                request As Func(Of String, CancellationToken, Task(Of Byte())), token As CancellationToken) As Task(Of SearchResults)
            Dim query = "search/tv?language=" & Uri.EscapeDataString(If(String.IsNullOrEmpty(language), "en", language)) & "&query="
            Dim page = Read(Of ShowPage)(Await request(query & Uri.EscapeDataString(title), token).ConfigureAwait(False))
            If Not page.Shows.Any() Then
                'TheTVDB adds the year to a name that is used more than once, TMDb does not
                Dim year = Text.RegularExpressions.Regex.Match(title, "^(.+?)\s*\((\d{4})\)$")
                If year.Success Then
                    page = Read(Of ShowPage)(Await request(String.Concat(query, Uri.EscapeDataString(year.Groups(1).Value),
                                                                         "&first_air_date_year=", year.Groups(2).Value), token).ConfigureAwait(False))
                End If
            End If

            Dim shows = page.Shows.Take(MaxResults).ToList()
            Dim ids = Await Task.WhenAll(shows.Select(Function(show) GetTvdbId(show.Id, findByImdb, request, token))).ConfigureAwait(False)
            Dim results As New SearchResults With {.IsSingle = page.Shows.Count() = 1 AndAlso ids(0) > 0}
            Dim known As New HashSet(Of Integer)
            For i = 0 To shows.Count - 1
                If ids(i) <= 0 OrElse Not known.Add(ids(i)) Then Continue For
                Dim show As New MediaContainers.TVShow With {
                    .Premiered = If(shows(i).FirstAirDate, String.Empty).Split("-"c)(0),
                    .Title = If(String.IsNullOrEmpty(shows(i).Name), If(shows(i).OriginalName, String.Empty), shows(i).Name),
                    .UniqueIDs = New MediaContainers.UniqueidContainer(Enums.ContentType.TVShow) With {.TVDbId = ids(i)}
                }
                results.Matches.Add(show)
                If i = 0 Then results.BestMatch = show
            Next
            Return results
        End Function

        Private Shared Async Function GetTvdbId(tmdbId As Integer, findByImdb As Func(Of String, Integer),
                                                request As Func(Of String, CancellationToken, Task(Of Byte())), token As CancellationToken) As Task(Of Integer)
            Try
                Dim ids = Read(Of ExternalIds)(Await request(String.Format("tv/{0}/external_ids", tmdbId), token).ConfigureAwait(False))
                If ids.TvdbId.GetValueOrDefault() > 0 Then Return ids.TvdbId.Value
                If Not String.IsNullOrEmpty(ids.ImdbId) Then Return Await GetTvdbIdByImdb(ids.ImdbId, findByImdb, token).ConfigureAwait(False)
            Catch ex As Exception When Not token.IsCancellationRequested
                Logger.Warn("TVDB ID of TMDb show {0} could not be read ({1}).", tmdbId, ex.GetBaseException().GetType().Name)
            End Try
            Return -1
        End Function

        ''' <summary>
        ''' TheTVDB library uses one connection for all its requests and fails if two of them run at the same time.
        ''' A lookup that does not finish in time only costs this show, not the shows that have been found already.
        ''' </summary>
        Private Shared Async Function GetTvdbIdByImdb(imdbId As String, findByImdb As Func(Of String, Integer), token As CancellationToken) As Task(Of Integer)
            Try
                Await ImdbLookups.WaitAsync(token).ConfigureAwait(False)
            Catch ex As OperationCanceledException
                Return -1
            End Try
            Dim lookup = Task.Run(Function()
                                      Try
                                          Return findByImdb(imdbId)
                                      Finally
                                          ImdbLookups.Release()
                                      End Try
                                  End Function)
            If Await Task.WhenAny(lookup, Task.Delay(Timeout.Infinite, token)).ConfigureAwait(False) IsNot lookup Then Return -1
            Return Await lookup.ConfigureAwait(False)
        End Function

        Private Shared Function Read(Of T)(content As Byte()) As T
            Using stream As New MemoryStream(content)
                Return DirectCast(New DataContractJsonSerializer(GetType(T)).ReadObject(stream), T)
            End Using
        End Function

        <DataContract>
        Private NotInheritable Class ShowPage
            <DataMember(Name:="results")>
            Private Property Results As Show()

            Friend ReadOnly Property Shows As IEnumerable(Of Show)
                Get
                    Return If(Results, New Show() {})
                End Get
            End Property
        End Class

        <DataContract>
        Private NotInheritable Class Show
            <DataMember(Name:="id")>
            Public Property Id As Integer
            <DataMember(Name:="name")>
            Public Property Name As String
            <DataMember(Name:="original_name")>
            Public Property OriginalName As String
            <DataMember(Name:="first_air_date")>
            Public Property FirstAirDate As String
        End Class

        <DataContract>
        Private NotInheritable Class ExternalIds
            <DataMember(Name:="tvdb_id")>
            Public Property TvdbId As Integer?
            <DataMember(Name:="imdb_id")>
            Public Property ImdbId As String
        End Class

    End Class

End Namespace
