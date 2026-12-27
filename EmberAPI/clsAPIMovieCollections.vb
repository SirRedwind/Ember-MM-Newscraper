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

Imports System.Collections.Concurrent
Imports System.Data.SQLite
Imports System.IO
Imports System.Threading
Imports System.Threading.Tasks
Imports NLog

''' <summary>
''' Compares the movie sets of the library with the collections of TMDB and finds what is missing or different
''' </summary>
Public NotInheritable Class MovieCollections

    Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()

    Private Const ParallelLookups As Integer = 8

    Public Class Collection
        Public Property ID As Integer
        Public Property Name As String
    End Class

    ''' <summary>
    ''' What TMDB says about one movie
    ''' </summary>
    Public Class Answer
        ''' <summary>
        ''' True if TMDB did not answer, so nothing is known about this movie
        ''' </summary>
        Public Property Failed As Boolean
        ''' <summary>
        ''' Nothing if the movie does not belong to a collection
        ''' </summary>
        Public Property Collection As Collection
    End Class

    Public Class Movie
        Public Property ID As Long
        Public Property Title As String
        Public Property Year As String
        ''' <summary>
        ''' The TMDB ID, or the IMDb ID if there is no other. Empty if the movie has none.
        ''' </summary>
        Public Property LookupID As String
        Public ReadOnly Property SetIDs As New List(Of Long)

        Public Overrides Function ToString() As String
            Return If(String.IsNullOrEmpty(Year), Title, String.Format("{0} ({1})", Title, Year))
        End Function
    End Class

    Public Class MovieSet
        Public Property ID As Long
        Public Property Title As String
        Public Property TMDbID As Integer = -1
    End Class

    Public Class Library
        Public ReadOnly Property Movies As New List(Of Movie)
        Public ReadOnly Property Sets As New Dictionary(Of Long, MovieSet)
        ''' <summary>
        ''' The language of most movies, for the names of the collections
        ''' </summary>
        Public Property Language As String = String.Empty
    End Class

    Public Enum Kind
        ''' <summary>
        ''' The movie is in no set, and the user has other movies of its collection
        ''' </summary>
        Missing
        ''' <summary>
        ''' The set has another name on TMDB
        ''' </summary>
        Renamed
        ''' <summary>
        ''' The movie is in a set, but TMDB has it in another collection
        ''' </summary>
        Moved
        ''' <summary>
        ''' The movie is in no set, and it is the only one of its collection
        ''' </summary>
        [Single]
    End Enum

    Public Class Item
        Public Property Kind As Kind
        Public Property Collection As Collection
        ''' <summary>
        ''' Nothing if the whole set is changed
        ''' </summary>
        Public Property Movie As Movie
        ''' <summary>
        ''' The set of the movie, or the set that gets another name
        ''' </summary>
        Public Property CurrentSet As MovieSet
        ''' <summary>
        ''' The set that gets the movie, Nothing if it has to be created
        ''' </summary>
        Public Property TargetSet As MovieSet
        ''' <summary>
        ''' True if the target set is not the set of the collection, but the user has the other movies of the collection there
        ''' </summary>
        Public Property IsLargerSet As Boolean
        ''' <summary>
        ''' Number of movies in the set that gets another name
        ''' </summary>
        Public Property MovieCount As Integer
        ''' <summary>
        ''' True if another movie has the same ID, so this can be a second version or extras
        ''' </summary>
        Public Property HasTwin As Boolean
        ''' <summary>
        ''' True if this is a change that is usually wanted
        ''' </summary>
        Public Property IsRecommended As Boolean

        Public ReadOnly Property TargetTitle As String
            Get
                Return If(Kind = Kind.Renamed OrElse TargetSet Is Nothing, Collection.Name, TargetSet.Title)
            End Get
        End Property
    End Class

    Public Class Comparison
        Public ReadOnly Property Items As New List(Of Item)
        ''' <summary>
        ''' The sets that are right but do not know their TMDB ID, with this ID
        ''' </summary>
        Public ReadOnly Property MissingSetIDs As New Dictionary(Of Long, Integer)
        Public Property Language As String = String.Empty
        ''' <summary>
        ''' Movies without an answer of TMDB
        ''' </summary>
        Public Property Failed As Integer
        Public Property WithoutID As Integer
    End Class

    Public Class Result
        Public Property Total As Integer
        Public Property Checked As Integer
        Public Property Added As Integer
        Public Property Renamed As Integer
        Public Property Moved As Integer
        Public ReadOnly Property NewSets As New HashSet(Of Long)
        Public ReadOnly Property Failed As New List(Of String)
    End Class

    Private Sub New()
    End Sub

    ''' <summary>
    ''' Asks TMDB for the collection of each movie, several at a time
    ''' </summary>
    ''' <exception cref="IOException">TMDB cannot be reached.</exception>
    Public Shared Function LookUp(ByVal library As Library, ByVal provider As Interfaces.MovieCollectionLookup, ByVal progress As IProgress(Of Integer), ByVal token As CancellationToken) As Dictionary(Of String, Answer)
        Dim ids = library.Movies.Select(Function(f) f.LookupID).Where(Function(f) Not String.IsNullOrEmpty(f)).Distinct.ToList
        Dim waiting As New ConcurrentQueue(Of String)(ids)
        Dim answers As New ConcurrentDictionary(Of String, Answer)
        Dim answered, failed As Integer
        Dim isUnreachable = Function() Volatile.Read(answered) = 0 AndAlso Volatile.Read(failed) >= ParallelLookups
        Dim work = Sub()
                       Dim id As String = Nothing
                       While Not token.IsCancellationRequested AndAlso Not isUnreachable() AndAlso waiting.TryDequeue(id)
                           Dim answer As Answer
                           Try
                               answer = provider.GetMovieCollection(id, library.Language, Function() token.IsCancellationRequested)
                           Catch ex As OperationCanceledException When token.IsCancellationRequested
                               Return
                           Catch ex As Exception
                               logger.Warn(ex, "[MovieCollections] A movie could not be looked up")
                               answer = New Answer With {.Failed = True}
                           End Try
                           answers(id) = answer
                           If answer.Failed Then Interlocked.Increment(failed) Else Interlocked.Increment(answered)
                           progress?.Report(CInt(Math.Floor(answers.Count * 100.0 / ids.Count)))
                       End While
                   End Sub
        'these threads wait most of the time, so they are not taken from the shared ones
        Task.WaitAll(Enumerable.Range(0, Math.Min(ParallelLookups, Math.Max(1, ids.Count))).
                     Select(Function(f) Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)).ToArray)
        token.ThrowIfCancellationRequested()
        If answered = 0 AndAlso failed > 0 Then Throw New IOException("TMDB did not answer.")
        Return New Dictionary(Of String, Answer)(answers)
    End Function

    Public Shared Function Compare(ByVal library As Library, ByVal answers As Dictionary(Of String, Answer)) As Comparison
        Dim result As New Comparison With {
            .Language = library.Language,
            .WithoutID = library.Movies.Where(Function(f) String.IsNullOrEmpty(f.LookupID)).Count,
            .Failed = library.Movies.Where(Function(f) Not String.IsNullOrEmpty(f.LookupID) AndAlso (Not answers.ContainsKey(f.LookupID) OrElse answers(f.LookupID).Failed)).Count
        }
        Dim known = library.Movies.Where(Function(f) Not String.IsNullOrEmpty(f.LookupID) AndAlso answers.ContainsKey(f.LookupID) AndAlso answers(f.LookupID).Collection IsNot Nothing).ToList
        Dim collections As New Dictionary(Of Long, Collection)
        For Each movie In known
            collections(movie.ID) = answers(movie.LookupID).Collection
        Next
        Dim twins As New HashSet(Of String)(library.Movies.Where(Function(f) Not String.IsNullOrEmpty(f.LookupID)).GroupBy(Function(f) f.LookupID).Where(Function(f) f.Count > 1).Select(Function(f) f.Key))
        Dim moviesOfSet = library.Movies.SelectMany(Function(f) f.SetIDs.Select(Function(g) New With {.SetID = g, .Movie = f})).ToLookup(Function(f) f.SetID, Function(f) f.Movie)

        'the set of each collection: the one with its ID, or else the one with its name
        Dim targets As New Dictionary(Of Integer, MovieSet)
        Dim byCollection = known.GroupBy(Function(f) collections(f.ID).ID).ToDictionary(Function(f) f.Key, Function(f) f.ToList)
        Dim wanted = byCollection.ToDictionary(Function(f) f.Key, Function(f) collections(f.Value(0).ID))
        For Each collection In wanted.Values
            Dim found = library.Sets.Values.Where(Function(f) f.TMDbID = collection.ID).OrderByDescending(Function(f) moviesOfSet(f.ID).Count).FirstOrDefault
            If found Is Nothing Then
                found = library.Sets.Values.FirstOrDefault(Function(f) String.Equals(f.Title, collection.Name, StringComparison.CurrentCultureIgnoreCase))
                If found IsNot Nothing Then result.MissingSetIDs(found.ID) = collection.ID
            End If
            If found IsNot Nothing Then targets(collection.ID) = found
        Next

        'a set whose movies all belong to one collection has only another name
        For Each candidate In library.Sets.Values.OrderByDescending(Function(f) moviesOfSet(f.ID).Count).ThenBy(Function(f) f.ID)
            Dim own = moviesOfSet(candidate.ID).Where(Function(f) collections.ContainsKey(f.ID)).Select(Function(f) collections(f.ID).ID).Distinct.ToList
            If own.Count <> 1 Then Continue For
            Dim collection = wanted(own(0))
            Dim target As MovieSet = Nothing
            Dim hasTarget = targets.TryGetValue(collection.ID, target)
            If String.Equals(candidate.Title, collection.Name, StringComparison.CurrentCulture) OrElse (hasTarget AndAlso target IsNot candidate) Then Continue For
            'another set can have this name already
            If library.Sets.Values.Any(Function(f) f IsNot candidate AndAlso String.Equals(f.Title, collection.Name, StringComparison.CurrentCultureIgnoreCase)) Then Continue For
            targets(collection.ID) = candidate
            'a set that has the ID already can have its own name on purpose
            result.Items.Add(New Item With {.Kind = Kind.Renamed, .Collection = collection, .CurrentSet = candidate, .TargetSet = candidate,
                             .MovieCount = moviesOfSet(candidate.ID).Count, .IsRecommended = candidate.TMDbID <> collection.ID})
        Next

        For Each movie In known
            Dim collection = collections(movie.ID)
            Dim target As MovieSet = Nothing
            targets.TryGetValue(collection.ID, target)
            If target IsNot Nothing AndAlso movie.SetIDs.Contains(target.ID) Then Continue For
            Dim item As New Item With {.Collection = collection, .HasTwin = twins.Contains(movie.LookupID), .Movie = movie, .TargetSet = target}
            If movie.SetIDs.Count = 0 Then
                Dim owned = byCollection(collection.ID)
                If target Is Nothing Then
                    'the user can have put the other movies of this collection into a larger set
                    Dim largest = owned.SelectMany(Function(f) f.SetIDs).GroupBy(Function(f) f).OrderByDescending(Function(f) f.Count).ThenBy(Function(f) f.Key).FirstOrDefault
                    If largest IsNot Nothing Then
                        item.TargetSet = library.Sets(largest.Key)
                        item.IsLargerSet = True
                    End If
                End If
                item.Kind = If(item.TargetSet Is Nothing AndAlso owned.Select(Function(f) f.LookupID).Distinct.Count = 1, Kind.Single, Kind.Missing)
                item.IsRecommended = item.Kind = Kind.Missing AndAlso Not item.HasTwin
            ElseIf movie.SetIDs.Count = 1 Then
                item.Kind = Kind.Moved
                item.CurrentSet = library.Sets(movie.SetIDs(0))
            Else
                Continue For
            End If
            result.Items.Add(item)
        Next
        Return result
    End Function

End Class

Partial Public Class Database

    ''' <summary>
    ''' Reads what is needed to compare the movie sets with the collections of TMDB, nothing is changed
    ''' </summary>
    Public Function MovieCollections_Load() As MovieCollections.Library
        Dim result As New MovieCollections.Library
        Dim languages As New List(Of String)
        Using command = _myvideosDBConn.CreateCommand()
            command.CommandText = "SELECT m.idMovie AS id, m.Title AS title, m.Year AS year, m.Language AS language, " &
                "(SELECT value FROM uniqueid WHERE media_id=m.idMovie AND media_type='movie' AND type='tmdb') AS tmdb, " &
                "(SELECT value FROM uniqueid WHERE media_id=m.idMovie AND media_type='movie' AND type='imdb') AS imdb FROM movie m ORDER BY m.idMovie;"
            Using reader = command.ExecuteReader()
                While reader.Read
                    Dim tmdb = reader("tmdb").ToString.Trim
                    Dim number As Integer
                    result.Movies.Add(New MovieCollections.Movie With {
                        .ID = CLng(reader("id")),
                        .LookupID = If(Integer.TryParse(tmdb, number) AndAlso number > 0, number.ToString(Globalization.CultureInfo.InvariantCulture), If(IMDbRatings.CleanId(reader("imdb").ToString), String.Empty)),
                        .Title = reader("title").ToString,
                        .Year = reader("year").ToString})
                    languages.Add(reader("language").ToString)
                End While
            End Using
            command.CommandText = "SELECT s.idSet AS id, s.Title AS title, s.TMDBColID AS column_id, " &
                "(SELECT value FROM uniqueid WHERE media_id=s.idSet AND media_type='set' AND type='tmdb') AS tmdb FROM sets s ORDER BY s.idSet;"
            Using reader = command.ExecuteReader()
                While reader.Read
                    Dim item As New MovieCollections.MovieSet With {.ID = CLng(reader("id")), .Title = reader("title").ToString}
                    Dim number As Integer
                    If (Integer.TryParse(reader("tmdb").ToString.Trim, number) OrElse Integer.TryParse(reader("column_id").ToString.Trim, number)) AndAlso number > 0 Then item.TMDbID = number
                    result.Sets(item.ID) = item
                End While
            End Using
            Dim movies = result.Movies.ToDictionary(Function(f) f.ID)
            command.CommandText = "SELECT DISTINCT idMovie, idSet FROM setlinkmovie;"
            Using reader = command.ExecuteReader()
                While reader.Read
                    Dim movie As MovieCollections.Movie = Nothing
                    If movies.TryGetValue(CLng(reader("idMovie")), movie) AndAlso result.Sets.ContainsKey(CLng(reader("idSet"))) Then movie.SetIDs.Add(CLng(reader("idSet")))
                End While
            End Using
        End Using
        result.Language = If(languages.Where(Function(f) f.Length > 0).GroupBy(Function(f) f).OrderByDescending(Function(f) f.Count).Select(Function(f) f.Key).FirstOrDefault, String.Empty)
        Return result
    End Function

    ''' <summary>
    ''' Changes the chosen sets and movies in the database and in the NFO files of the movies, and sends them to other programs, like Kodi.
    ''' Locked movies are changed too and stay locked, nothing else of a movie is changed.
    ''' </summary>
    ''' <param name="progress">Gets the number of finished movies and the name of the next one</param>
    ''' <exception cref="DatabaseBackupException">There is no backup, so nothing has been changed.</exception>
    Public Function MovieCollections_Apply(ByVal comparison As MovieCollections.Comparison, ByVal items As ICollection(Of MovieCollections.Item),
                                           ByVal progress As Action(Of Integer, String), ByVal isCanceled As Func(Of Boolean)) As MovieCollections.Result
        Dim result As New MovieCollections.Result With {.Total = items.Sum(Function(f) If(f.Kind = MovieCollections.Kind.Renamed, f.MovieCount, 1))}
        DatabaseBackup.Create(_myvideosDBConn, MyVideosDBFile, DatabaseBackup.Reason.BeforeCollections)

        Using transaction = _myvideosDBConn.BeginTransaction()
            For Each entry In comparison.MissingSetIDs
                MovieCollections_SetID(entry.Key, entry.Value)
            Next
            transaction.Commit()
        End Using

        For Each item In items.Where(Function(f) f.Kind = MovieCollections.Kind.Renamed)
            If isCanceled() Then Return result
            MovieCollections_Rename(item, result, progress)
        Next

        'a collection that gets its own set also gets its missing movies there
        Dim moved As New HashSet(Of Integer)(items.Where(Function(f) f.Kind = MovieCollections.Kind.Moved).Select(Function(f) f.Collection.ID))
        Dim created As New Dictionary(Of Integer, Long)
        For Each item In items.Where(Function(f) f.Kind <> MovieCollections.Kind.Renamed).
            OrderBy(Function(f) f.Kind <> MovieCollections.Kind.Moved).ThenBy(Function(f) f.TargetTitle, StringComparer.CurrentCultureIgnoreCase)
            If isCanceled() Then Exit For
            Dim name = item.Movie.ToString
            progress?.Invoke(result.Checked, name)
            result.Checked += 1
            Try
                Dim element = Load_Movie(item.Movie.ID)
                If Not element.IsOnline Then
                    result.Failed.Add(name)
                    Continue For
                End If
                Dim setID As Long
                If item.TargetSet IsNot Nothing AndAlso Not (item.IsLargerSet AndAlso moved.Contains(item.Collection.ID)) Then
                    setID = item.TargetSet.ID
                ElseIf Not created.TryGetValue(item.Collection.ID, setID) Then
                    Dim newSet As New DBElement(Enums.ContentType.MovieSet) With {.Language = comparison.Language, .MovieSet = New MediaContainers.Movieset With {.Title = item.Collection.Name}}
                    newSet.MovieSet.UniqueIDs.TMDbId = item.Collection.ID
                    setID = Save_MovieSet(newSet, False, True, False, False, False).ID
                    created(item.Collection.ID) = setID
                    result.NewSets.Add(setID)
                End If
                If item.CurrentSet IsNot Nothing Then element.Movie.Sets.RemoveSet(item.CurrentSet.ID)
                Dim target = Load_Movieset_Details(setID)
                element.Movie.Sets.Add(target)
                element.Movie.UniqueIDs.TMDbCollectionId = item.Collection.ID
                Save_Movie(element, False, True, False, True, False)
                If item.Kind = MovieCollections.Kind.Moved Then result.Moved += 1 Else result.Added += 1
                If Not MovieCollections_IsInNfo(element, target.Title) Then result.Failed.Add(name)
            Catch ex As Exception
                logger.Error(ex, String.Format("[MovieCollections] {0} could not be changed", name))
                result.Failed.Add(name)
            End Try
        Next
        logger.Info(String.Format("[MovieCollections] {0} movies added, {1} moved, {2} sets renamed, {3} new sets. {4} of {5} movies checked. Failed: {6}",
                                  result.Added, result.Moved, result.Renamed, result.NewSets.Count, result.Checked, result.Total, String.Join(" | ", result.Failed)))
        Return result
    End Function

    ''' <summary>
    ''' All movies of the set are changed together, so that no set exists under two names
    ''' </summary>
    Private Sub MovieCollections_Rename(ByVal item As MovieCollections.Item, ByVal result As MovieCollections.Result, ByVal progress As Action(Of Integer, String))
        Dim before = result.Checked
        progress?.Invoke(before, item.Collection.Name)
        Try
            Dim element = Load_Movieset(item.CurrentSet.ID)
            If Not element.IsOnline Then
                result.Failed.Add(item.CurrentSet.Title)
                Return
            End If
            'the images are saved under the new name
            element.MovieSet.Title = item.Collection.Name
            element.MovieSet.UniqueIDs.TMDbId = item.Collection.ID
            Save_MovieSet(element, False, True, True, False, False)
            result.Renamed += 1
            For Each movieID In element.MoviesInSet.Select(Function(f) f.DBMovie.ID)
                Dim movie = Load_Movie(movieID)
                Dim name = movie.Movie.Title
                progress?.Invoke(result.Checked, name)
                result.Checked += 1
                Try
                    Save_Movie(movie, False, True, False, True, False)
                    If Not MovieCollections_IsInNfo(movie, item.Collection.Name) Then result.Failed.Add(name)
                Catch ex As Exception
                    logger.Error(ex, String.Format("[MovieCollections] {0} could not be changed", name))
                    result.Failed.Add(name)
                End Try
            Next
            ModulesManager.Instance.RunGeneric(Enums.ModuleEventType.Sync_MovieSet, Nothing, Nothing, False, Load_Movieset(item.CurrentSet.ID))
        Catch ex As Exception
            logger.Error(ex, String.Format("[MovieCollections] {0} could not be renamed", item.CurrentSet.Title))
            result.Failed.Add(item.CurrentSet.Title)
        Finally
            result.Checked = before + item.MovieCount
        End Try
    End Sub

    Private Function Load_Movieset_Details(ByVal idSet As Long) As MediaContainers.MoviesetDetails
        Using command = _myvideosDBConn.CreateCommand()
            command.CommandText = "SELECT Title, Plot FROM sets WHERE idSet=@id;"
            command.Parameters.AddWithValue("@id", idSet)
            Using reader = command.ExecuteReader()
                If Not reader.Read Then Throw New InvalidDataException("The movie set does not exist any more.")
                Return New MediaContainers.MoviesetDetails With {
                    .ID = idSet, .Plot = reader("Plot").ToString, .Title = reader("Title").ToString, .UniqueIDs = Get_UniqueIDsForItem(idSet, Enums.ContentType.MovieSet)}
            End Using
        End Using
    End Function

    Private Sub MovieCollections_SetID(ByVal idSet As Long, ByVal collectionID As Integer)
        Dim ids = Get_UniqueIDsForItem(idSet, Enums.ContentType.MovieSet)
        ids.TMDbId = collectionID
        Set_UniqueIDsForItem(idSet, Enums.ContentType.MovieSet, ids)
        Using command = _myvideosDBConn.CreateCommand()
            command.CommandText = "UPDATE sets SET TMDBColID=@value WHERE idSet=@id;"
            command.Parameters.AddWithValue("@value", collectionID.ToString(Globalization.CultureInfo.InvariantCulture))
            command.Parameters.AddWithValue("@id", idSet)
            command.ExecuteNonQuery()
        End Using
    End Sub

    ''' <summary>
    ''' A failed or read-only NFO file is not reported by the save itself
    ''' </summary>
    Private Shared Function MovieCollections_IsInNfo(ByVal movie As DBElement, ByVal title As String) As Boolean
        Dim text = New Xml.Linq.XText(title).ToString
        Return FileUtils.GetFilenameList.Movie(movie, Enums.ModifierType.MainNFO).Distinct(StringComparer.OrdinalIgnoreCase).
            All(Function(f) File.Exists(f) AndAlso File.ReadAllText(f).Contains(text))
    End Function

End Class
