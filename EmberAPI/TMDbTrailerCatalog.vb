Imports System.Collections.ObjectModel

' The two TMDb modules load independently. Share only the ordered video data they need.
Public NotInheritable Class TMDbTrailerCatalog
    Public Const DefaultLanguage As String = "en-US"
    Private Const Capacity As Integer = 128
    Private Shared ReadOnly Lifetime As TimeSpan = TimeSpan.FromMinutes(5)
    Private Shared ReadOnly Catalogs As New Dictionary(Of (ApiKey As String, MovieId As Integer, Language As String),
                                                          (Expires As DateTime, Videos As ReadOnlyCollection(Of Video)))

    Private Sub New()
    End Sub

    Private Shared Function CacheLanguage(language As String) As String
        Return If(String.IsNullOrEmpty(language), DefaultLanguage, language).ToLowerInvariant()
    End Function

    Public Structure Video
        Public ReadOnly Site As String
        Public ReadOnly Key As String
        Public ReadOnly Language As String
        Public ReadOnly Type As String
        Public ReadOnly Name As String

        Public Sub New(site As String, key As String, language As String, type As String)
            Me.New(site, key, language, type, Nothing)
        End Sub

        Public Sub New(site As String, key As String, language As String, type As String, name As String)
            Me.Site = site
            Me.Key = key
            Me.Language = language
            Me.Type = type
            Me.Name = name
        End Sub
    End Structure

    Public Shared Function Read(apiKey As String, movieId As Integer, language As String) As IReadOnlyList(Of Video)
        Dim key = (apiKey, movieId, CacheLanguage(language))
        SyncLock Catalogs
            Dim entry As (Expires As DateTime, Videos As ReadOnlyCollection(Of Video)) = Nothing
            If Not Catalogs.TryGetValue(key, entry) Then Return Nothing
            If entry.Expires > DateTime.UtcNow Then Return entry.Videos
            Catalogs.Remove(key)
            Return Nothing
        End SyncLock
    End Function

    Public Shared Function Store(apiKey As String, movieId As Integer, language As String,
                                 videos As IEnumerable(Of Video)) As IReadOnlyList(Of Video)
        Dim snapshot = Array.AsReadOnly(videos.ToArray())
        If movieId <= 0 OrElse String.IsNullOrWhiteSpace(apiKey) Then Return snapshot

        Dim key = (apiKey, movieId, CacheLanguage(language))
        SyncLock Catalogs
            If Catalogs.Count >= Capacity AndAlso Not Catalogs.ContainsKey(key) Then
                Catalogs.Remove(Catalogs.OrderBy(Function(entry) entry.Value.Expires).First().Key)
            End If
            Catalogs(key) = (DateTime.UtcNow.Add(Lifetime), snapshot)
        End SyncLock
        Return snapshot
    End Function
End Class
