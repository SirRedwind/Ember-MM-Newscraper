Imports NLog
Imports System.IO
Imports System.Text.RegularExpressions
Imports System.Xml.Linq
Imports System.Xml.Serialization

''' <summary>
''' Parts of an NFO that Kodi knows and Ember has no own field for: tags Ember does not use, one NFO for each episode of a
''' file with several episodes (Kodi 22) and the set.nfo in the movie set folder (Kodi 22)
''' </summary>
Public NotInheritable Class NfoExtras

    Private Shared ReadOnly logger As Logger = LogManager.GetCurrentClassLogger()
    Private Shared ReadOnly KnownTags As New Concurrent.ConcurrentDictionary(Of Type, HashSet(Of String))
    'only known during a scrape because it is not stored in the database, so a saved value is kept as well
    Private Const OriginalLanguageTag As String = "originallanguage"

    Private Sub New()
    End Sub

#Region "Unknown tags"

    ''' <summary>
    ''' Adds the tags and root attributes of the existing NFO that Ember does not use to the new text.
    ''' Saving the same content again gives the same text.
    ''' </summary>
    Friend Shared Function KeepUnknownTags(ByVal contentType As Type, ByVal rootName As String, ByVal newText As String, ByVal existing As XElement) As String
        If existing Is Nothing Then Return newText
        Try
            Dim known = GetKnownTags(contentType)
            Dim hasLanguage = newText.Contains(String.Concat("<", OriginalLanguageTag, ">"))
            Dim tags = existing.Elements().Where(Function(f) Not known.Contains(f.Name.LocalName) OrElse
                (Not hasLanguage AndAlso f.Name.LocalName.Equals(OriginalLanguageTag, StringComparison.OrdinalIgnoreCase))).ToList
            Dim attributes = existing.Attributes().Where(Function(f) Not f.IsNamespaceDeclaration AndAlso f.Name.Namespace = XNamespace.None).ToList
            If tags.Count = 0 AndAlso attributes.Count = 0 Then Return newText

            Dim rootStart = newText.IndexOf(String.Concat("<", rootName), StringComparison.Ordinal)
            Dim rootEnd = newText.LastIndexOf(String.Concat("</", rootName, ">"), StringComparison.Ordinal)
            If rootStart < 0 OrElse rootEnd < rootStart Then Return newText
            If IsOtherTitle(existing, XElement.Parse(newText.Substring(rootStart, rootEnd - rootStart + rootName.Length + 3))) Then Return newText

            newText = newText.Insert(rootEnd, String.Concat(tags.Select(Function(f) String.Concat("  ", ToText(f), Environment.NewLine))))
            Return newText.Insert(rootStart + rootName.Length + 1, String.Concat(attributes.Select(Function(f) String.Concat(" ", f.ToString))))
        Catch ex As Exception
            logger.Warn(ex, "[NFO] Additional tags could not be kept")
            Return newText
        End Try
    End Function

    ''' <summary>
    ''' All elements with this name in the text of an NFO, also if it holds several or is followed by a link
    ''' </summary>
    Friend Shared Function ReadRoots(ByVal text As String, ByVal rootName As String) As List(Of XElement)
        Dim roots As New List(Of XElement)
        If String.IsNullOrEmpty(text) Then Return roots
        For Each entry As Match In Regex.Matches(text, String.Format("<{0}(\s[^>]*)?>.*?</{0}\s*>", rootName), RegexOptions.IgnoreCase Or RegexOptions.Singleline)
            Try
                roots.Add(XElement.Parse(entry.Value, LoadOptions.PreserveWhitespace))
            Catch ex As Xml.XmlException
                logger.Warn("[NFO] An existing NFO could not be read, its additional tags are not kept: {0}", ex.Message)
            End Try
        Next
        Return roots
    End Function

    Friend Shared Function ReadRoot(ByVal filePath As String, ByVal rootName As String) As XElement
        Try
            If File.Exists(filePath) Then Return ReadRoots(File.ReadAllText(filePath), rootName).FirstOrDefault
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            logger.Warn("[NFO] ""{0}"" could not be read, its additional tags are not kept: {1}", filePath, ex.Message)
        End Try
        Return Nothing
    End Function

    ''' <summary>
    ''' The database does not have the IDs of the actors of a movie or show. They are taken from the existing NFO, but never replace others.
    ''' </summary>
    Friend Shared Sub KeepActorIds(ByVal actors As List(Of MediaContainers.Person), ByVal existing As XElement)
        If existing Is Nothing OrElse actors Is Nothing Then Return
        Dim getValue = Function(actor As XElement, name As String) If(actor.Elements().FirstOrDefault(Function(f) f.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))?.Value, String.Empty).Trim
        Dim known = existing.Elements().Where(Function(f) f.Name.LocalName.Equals("actor", StringComparison.OrdinalIgnoreCase)).ToLookup(Function(f) getValue(f, "name"), StringComparer.OrdinalIgnoreCase)
        For Each actor In actors
            If String.IsNullOrEmpty(actor.Name) Then Continue For
            Dim same = known(actor.Name.Trim).ToList
            'two people with the same name can only be told apart by their role
            If same.Count > 1 Then same = same.Where(Function(f) getValue(f, "role").Equals(If(actor.Role, String.Empty).Trim, StringComparison.OrdinalIgnoreCase)).ToList
            If Not same.Count = 1 Then Continue For
            Dim tmdbId = getValue(same(0), "tmdbid")
            If actor.TMDbIdSpecified AndAlso Not String.IsNullOrEmpty(tmdbId) AndAlso Not actor.TMDbId = tmdbId Then Continue For 'someone else
            If Not actor.TMDbIdSpecified Then actor.TMDbId = tmdbId
            If Not actor.IMDbIdSpecified Then actor.IMDbId = getValue(same(0), "imdbid")
            If Not actor.TVDbIdSpecified Then actor.TVDbId = getValue(same(0), "tvdbid")
        Next
    End Sub

    Private Shared Function ToText(ByVal element As XElement) As String
        Return element.ToString(SaveOptions.DisableFormatting).Replace(vbCrLf, vbLf).Replace(vbLf, Environment.NewLine)
    End Function

    ''' <summary>
    ''' Tags of another movie, TV show or episode must not be taken over after a wrong match has been corrected
    ''' </summary>
    Private Shared Function IsOtherTitle(ByVal existing As XElement, ByVal current As XElement) As Boolean
        Dim getIds = Function(root As XElement) root.Elements().
            Where(Function(f) f.Name.LocalName.Equals("uniqueid", StringComparison.OrdinalIgnoreCase) AndAlso f.Attribute("type") IsNot Nothing AndAlso f.Value.Trim.Length > 0).
            GroupBy(Function(f) f.Attribute("type").Value.ToLowerInvariant).
            ToDictionary(Function(f) f.Key, Function(f) f.First.Value.Trim)
        Dim oldIds = getIds(existing), newIds = getIds(current)
        Dim sameTypes = oldIds.Keys.Intersect(newIds.Keys).ToList
        If sameTypes.Count > 0 Then Return Not sameTypes.Any(Function(f) oldIds(f).Equals(newIds(f), StringComparison.OrdinalIgnoreCase))

        'older NFOs without uniqueid
        Dim oldImdb = GetImdbId(existing), newImdb = GetImdbId(current)
        Return oldImdb IsNot Nothing AndAlso newImdb IsNot Nothing AndAlso Not oldImdb.Equals(newImdb, StringComparison.OrdinalIgnoreCase)
    End Function

    Private Shared Function GetImdbId(ByVal root As XElement) As String
        Return root.Elements().Where(Function(f) f.Name.LocalName = "id" OrElse f.Name.LocalName = "uniqueid").
            Select(Function(f) f.Value.Trim).FirstOrDefault(Function(f) f.StartsWith("tt", StringComparison.OrdinalIgnoreCase))
    End Function

    Private Shared Function GetKnownTags(ByVal contentType As Type) As HashSet(Of String)
        Return KnownTags.GetOrAdd(contentType,
            Function(key)
                Dim names As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                For Each prop In key.GetProperties()
                    If prop.IsDefined(GetType(XmlIgnoreAttribute), True) Then Continue For
                    For Each attribute In prop.GetCustomAttributes(True)
                        If TypeOf attribute Is XmlElementAttribute Then
                            names.Add(DirectCast(attribute, XmlElementAttribute).ElementName)
                        ElseIf TypeOf attribute Is XmlArrayAttribute Then
                            names.Add(DirectCast(attribute, XmlArrayAttribute).ElementName)
                        ElseIf TypeOf attribute Is XmlAnyElementAttribute Then
                            names.Add(DirectCast(attribute, XmlAnyElementAttribute).Name)
                        End If
                    Next
                    names.Add(prop.Name)
                Next
                Return names
            End Function)
    End Function

#End Region 'Unknown tags

#Region "Episodes sharing a file"

    ''' <summary>
    ''' Kodi 22 reads "name-S01E02.nfo" for each episode of a file with several episodes, older versions read all from "name.nfo"
    ''' </summary>
    Public Shared Function GetEpisodeNfoPath(ByVal videoPath As String, ByVal season As Integer, ByVal episode As Integer) As String
        If String.IsNullOrEmpty(videoPath) OrElse season < 0 OrElse episode < 0 Then Return String.Empty
        Return String.Format("{0}-S{1:00}E{2:00}.nfo", FileUtils.Common.RemoveExtFromPath(videoPath), season, episode)
    End Function

    ''' <summary>
    ''' The existing NFOs of single episodes that belong to this video file
    ''' </summary>
    Public Shared Function GetEpisodeNfoFiles(ByVal videoPath As String) As List(Of String)
        Try
            Dim basePath = FileUtils.Common.RemoveExtFromPath(videoPath)
            Dim folder = Path.GetDirectoryName(basePath)
            If Not Directory.Exists(folder) Then Return New List(Of String)
            Dim pattern = String.Concat("^", Regex.Escape(Path.GetFileName(basePath)), "-S\d{2,}E\d{2,}\.nfo$")
            Return Directory.EnumerateFiles(folder, "*.nfo").Where(Function(f) Regex.IsMatch(Path.GetFileName(f), pattern, RegexOptions.IgnoreCase)).ToList
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException
            logger.Warn("[NFO] The episode NFOs of ""{0}"" could not be listed: {1}", videoPath, ex.Message)
            Return New List(Of String)
        End Try
    End Function

#End Region 'Episodes sharing a file

#Region "Movie sets"

    ''' <summary>
    ''' Kodi 22 reads title and plot of a movie set from "set.nfo" in the folder of the set
    ''' </summary>
    ''' <returns>Empty if Kodi's movie set folder is not in use</returns>
    Public Shared Function GetSetNfoPath(ByVal setTitle As String) As String
        If String.IsNullOrEmpty(setTitle) OrElse Not Master.eSettings.MovieSetUseMatrix OrElse String.IsNullOrEmpty(Master.eSettings.MovieSetPathMatrix) Then Return String.Empty
        Dim folder = FileUtils.GetFilenameList.CleanDirectoryForKodi(setTitle)
        If String.IsNullOrEmpty(folder) Then Return String.Empty
        Return Path.Combine(Master.eSettings.MovieSetPathMatrix, folder, "set.nfo")
    End Function

    Friend Shared Sub SaveSetNfo(ByVal movieSet As MediaContainers.Movieset)
        Dim target = GetSetNfoPath(movieSet.Title)
        If String.IsNullOrEmpty(target) OrElse Not movieSet.PlotSpecified Then Return
        Try
            If Not Directory.Exists(Master.eSettings.MovieSetPathMatrix) Then
                logger.Warn("[NFO] ""{0}"" has not been saved, the movie set folder is not available", target)
                Return
            End If

            Dim root As XElement = Nothing
            Dim existingText As String = Nothing
            If File.Exists(target) Then
                existingText = File.ReadAllText(target)
                root = ReadRoots(existingText, "set").FirstOrDefault
                If root Is Nothing Then
                    logger.Warn("[NFO] ""{0}"" could not be read and was left unchanged", target)
                    Return
                End If
                'without the old layout the text is formatted evenly again
                root = XElement.Parse(root.ToString(SaveOptions.DisableFormatting))
            Else
                root = New XElement("set", New XElement("title", movieSet.Title))
            End If

            'a title or other tags changed for Kodi are kept
            Dim plot = movieSet.Plot.Replace(vbCrLf, vbLf)
            Dim overview = root.Element("overview")
            If overview Is Nothing Then
                root.Add(New XElement("overview", plot))
            Else
                overview.Value = plot
            End If

            Dim text = String.Concat("<?xml version=""1.0"" encoding=""utf-8""?>", Environment.NewLine,
                                     root.ToString().Replace(vbCrLf, vbLf).Replace(vbLf, Environment.NewLine), Environment.NewLine)
            If text = existingText Then Return
            Directory.CreateDirectory(Path.GetDirectoryName(target))
            File.WriteAllText(target, text)
        Catch ex As Exception
            logger.Error(ex, String.Format("[NFO] ""{0}"" could not be saved", target))
        End Try
    End Sub

    Friend Shared Sub DeleteSetNfo(ByVal setTitle As String)
        Dim target = GetSetNfoPath(setTitle)
        If String.IsNullOrEmpty(target) Then Return
        Try
            If File.Exists(target) Then File.Delete(target)
        Catch ex As Exception
            logger.Error(ex, String.Format("[NFO] ""{0}"" could not be deleted", target))
        End Try
    End Sub

#End Region 'Movie sets

End Class
