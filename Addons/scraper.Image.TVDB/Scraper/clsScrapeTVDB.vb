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
Imports System.Threading

Namespace TVDBs

    Public Class Scraper

#Region "Fields"

        Shared _Logger As Logger = LogManager.GetCurrentClassLogger()

        Private ReadOnly _ApiKey As String
        Private ReadOnly _cancellationPending As Func(Of Boolean)
        Private ReadOnly _requestTimeout As TimeSpan
        Private _TVDBMirror As TVDB.Model.Mirror

#End Region 'Fields

#Region "Methods"

        Public Sub New(ByVal SpecialSettings As TVDB_Image.SpecialSettings)
            Me.New(SpecialSettings, Nothing, TVDBSeriesArchive.DefaultTimeout)
        End Sub

        Friend Sub New(specialSettings As TVDB_Image.SpecialSettings, cancellationPending As Func(Of Boolean), requestTimeout As TimeSpan)
            _ApiKey = SpecialSettings.ApiKey
            _cancellationPending = cancellationPending
            _requestTimeout = requestTimeout
            _TVDBMirror = New TVDB.Model.Mirror With {.Address = "http://thetvdb.com", .ContainsBannerFile = True, .ContainsXmlFile = True, .ContainsZipFile = False}
        End Sub

        Public Function GetAllImages_TV(ByVal tvdbId As Integer, ByVal filteredModifiers As Structures.ScrapeModifiers, ByVal language As String) As MediaContainers.SearchResultsContainer
            Return GetAllImages_TV(tvdbId, filteredModifiers, language, Enums.EpisodeOrdering.Standard)
        End Function

        Public Function GetAllImages_TV(tvdbId As Integer, filteredModifiers As Structures.ScrapeModifiers, language As String,
                                        ordering As Enums.EpisodeOrdering) As MediaContainers.SearchResultsContainer
            ThrowIfCancelled()
            Dim includeBanners = filteredModifiers.MainBanner OrElse filteredModifiers.MainFanart OrElse
                filteredModifiers.MainPoster OrElse filteredModifiers.MainKeyart OrElse filteredModifiers.SeasonBanner OrElse filteredModifiers.SeasonPoster
            If Not (filteredModifiers.EpisodePoster OrElse includeBanners) Then Return New MediaContainers.SearchResultsContainer

            Dim localized As MediaContainers.SearchResultsContainer = Nothing
            If HasLocalizedArchive(language) Then
                localized = ProjectImages(GetFullSeriesById(tvdbId, language, filteredModifiers.EpisodePoster, includeBanners), filteredModifiers, ordering)
            End If
            Dim english = ProjectImages(GetFullSeriesById(tvdbId, "en", filteredModifiers.EpisodePoster, includeBanners), filteredModifiers, ordering)
            If localized Is Nothing Then Return english

            MergeFallback(localized.EpisodePosters, english.EpisodePosters)
            MergeFallback(localized.MainBanners, english.MainBanners)
            MergeFallback(localized.MainFanarts, english.MainFanarts)
            MergeFallback(localized.MainPosters, english.MainPosters)
            MergeFallback(localized.SeasonBanners, english.SeasonBanners)
            MergeFallback(localized.SeasonPosters, english.SeasonPosters)
            Return localized
        End Function

        Private Shared Function HasLocalizedArchive(language As String) As Boolean
            Return Not String.IsNullOrWhiteSpace(language) AndAlso Not String.Equals(language, "en", StringComparison.OrdinalIgnoreCase)
        End Function

        Private Sub MergeFallback(preferred As List(Of MediaContainers.Image), fallback As List(Of MediaContainers.Image))
            Dim seen As New HashSet(Of (Url As String, Language As String, Season As Integer, Episode As Integer))(
                preferred.Select(Function(image) (image.URLOriginal, image.ShortLang, image.Season, image.Episode)))
            For Each image In fallback
                ThrowIfCancelled()
                If seen.Add((image.URLOriginal, image.ShortLang, image.Season, image.Episode)) Then preferred.Add(image)
            Next
        End Sub

        Private Function GetFullSeriesById(ByVal tvdbId As Integer, ByVal language As String,
                                            ByVal includeEpisodes As Boolean, ByVal includeBanners As Boolean) As TVDBSeriesArchive
            ThrowIfCancelled()
            Try
                Using cancellation As New CancellationTokenSource()
                    Dim token = cancellation.Token
                    Dim pending = Task.Run(Function() TVDBSeriesArchive.Download(tvdbId, language, _ApiKey, _TVDBMirror, _Logger,
                                                                               includeEpisodes, False, includeBanners, token, _requestTimeout))
                    While Task.WaitAny({pending}, 50) = -1
                        If If(_cancellationPending?.Invoke(), False) Then cancellation.Cancel()
                    End While
                    ThrowIfCancelled()
                    Return pending.GetAwaiter().GetResult()
                End Using
            Catch ex As Exception When Not TypeOf ex Is OperationCanceledException
                _Logger.Warn("TVDB artwork archive for series {0}, language {1}, failed ({2}).", tvdbId, language, ex.GetType().Name)
                Return Nothing
            End Try
        End Function

        Private Sub ThrowIfCancelled()
            If If(_cancellationPending?.Invoke(), False) Then Throw New OperationCanceledException()
        End Sub

        Private Function ProjectImages(results As TVDBSeriesArchive, filteredModifiers As Structures.ScrapeModifiers,
                                      ordering As Enums.EpisodeOrdering) As MediaContainers.SearchResultsContainer
            Dim alImagesContainer As New MediaContainers.SearchResultsContainer
            If results Is Nothing Then Return alImagesContainer

            Try
                'EpisodePoster
                If filteredModifiers.EpisodePoster Then
                    For Each tEpisode As TVDB.Model.Episode In Results.Episodes.Where(Function(f) Not String.IsNullOrEmpty(f.PictureFilename))
                        ThrowIfCancelled()
                        Dim seasonNumber = tEpisode.SeasonNumber
                        Dim episodeNumber = tEpisode.Number
                        Select Case ordering
                            Case Enums.EpisodeOrdering.DVD
                                If Not (tEpisode.DVDEpisodeNumber >= 0 AndAlso tEpisode.DVDEpisodeNumber <= Integer.MaxValue) Then Continue For
                                seasonNumber = tEpisode.DVDSeason
                                episodeNumber = CInt(tEpisode.DVDEpisodeNumber)
                            Case Enums.EpisodeOrdering.Absolute
                                seasonNumber = 1
                                episodeNumber = tEpisode.AbsoluteNumber
                        End Select
                        If seasonNumber < 0 OrElse episodeNumber < 0 Then Continue For
                        Dim img As New MediaContainers.Image With {
                            .Episode = episodeNumber,
                            .Height = CStr(tEpisode.ThumbHeight),
                            .LongLang = If(tEpisode.Language IsNot Nothing, Localization.Languages.Get_Name_By_Alpha2(tEpisode.Language), String.Empty),
                            .Scraper = "TVDB",
                            .Season = seasonNumber,
                            .ShortLang = If(tEpisode.Language IsNot Nothing, tEpisode.Language, String.Empty),
                            .URLOriginal = String.Concat(_TVDBMirror.Address, "/banners/", tEpisode.PictureFilename),
                            .URLThumb = If(Not String.IsNullOrEmpty(tEpisode.PictureFilename), String.Concat(_TVDBMirror.Address, "/banners/_cache/", tEpisode.PictureFilename), String.Empty),
                            .Width = CStr(tEpisode.ThumbWidth)
                        }
                        alImagesContainer.EpisodePosters.Add(img)
                    Next
                End If

                'MainBanner
                If filteredModifiers.MainBanner Then
                    For Each image As TVDB.Model.Banner In Results.Banners.Where(Function(f) f IsNot Nothing AndAlso f.Type = TVDB.Model.BannerTyp.series)
                        Dim img As New MediaContainers.Image With {
                            .Height = "140",
                            .LongLang = If(image.Language IsNot Nothing, Localization.Languages.Get_Name_By_Alpha2(image.Language), String.Empty),
                            .Scraper = "TVDB",
                            .Season = image.Season,
                            .ShortLang = If(image.Language IsNot Nothing, image.Language, String.Empty),
                            .URLOriginal = String.Concat(_TVDBMirror.Address, "/banners/", image.BannerPath),
                            .URLThumb = If(Not String.IsNullOrEmpty(image.ThumbnailPath), String.Concat(_TVDBMirror.Address, "/banners/", image.ThumbnailPath), String.Empty),
                            .VoteAverage = CStr(image.Rating),
                            .VoteCount = image.RatingCount,
                            .Width = "758"
                        }
                        alImagesContainer.MainBanners.Add(img)
                    Next
                End If

                'SeasonBanner
                If filteredModifiers.SeasonBanner Then
                    For Each image As TVDB.Model.Banner In Results.Banners.Where(Function(f) f IsNot Nothing AndAlso f.Type = TVDB.Model.BannerTyp.season AndAlso Not String.IsNullOrEmpty(f.BannerPath) AndAlso f.BannerPath.Contains("seasonswide"))
                        Dim img As New MediaContainers.Image With {
                            .Height = "140",
                            .LongLang = If(image.Language IsNot Nothing, Localization.Languages.Get_Name_By_Alpha2(image.Language), String.Empty),
                            .Scraper = "TVDB",
                            .Season = image.Season,
                            .ShortLang = If(image.Language IsNot Nothing, image.Language, String.Empty),
                            .URLOriginal = String.Concat(_TVDBMirror.Address, "/banners/", image.BannerPath),
                            .URLThumb = If(Not String.IsNullOrEmpty(image.ThumbnailPath), String.Concat(_TVDBMirror.Address, "/banners/", image.ThumbnailPath), String.Empty),
                            .VoteAverage = CStr(image.Rating),
                            .VoteCount = image.RatingCount,
                            .Width = "758"
                        }
                        alImagesContainer.SeasonBanners.Add(img)
                    Next
                End If

                'MainFanart
                If filteredModifiers.MainFanart Then
                    For Each image As TVDB.Model.Banner In Results.Banners.Where(Function(f) f IsNot Nothing AndAlso f.Type = TVDB.Model.BannerTyp.fanart)
                        alImagesContainer.MainFanarts.Add(New MediaContainers.Image With {
                                                          .Height = StringUtils.StringToSize(image.Dimension).Height.ToString,
                                                          .LongLang = If(image.Language IsNot Nothing, Localization.Languages.Get_Name_By_Alpha2(image.Language), String.Empty),
                                                          .Scraper = "TVDB",
                                                          .Season = image.Season,
                                                          .ShortLang = If(image.Language IsNot Nothing, image.Language, String.Empty),
                                                          .URLOriginal = String.Concat(_TVDBMirror.Address, "/banners/", image.BannerPath),
                                                          .URLThumb = If(Not String.IsNullOrEmpty(image.ThumbnailPath), String.Concat(_TVDBMirror.Address, "/banners/", image.ThumbnailPath), String.Empty),
                                                          .VoteAverage = CStr(image.Rating),
                                                          .VoteCount = image.RatingCount,
                                                          .Width = StringUtils.StringToSize(image.Dimension).Width.ToString
                                                          })
                    Next
                End If

                'MainPoster / MainKeyart
                If filteredModifiers.MainPoster OrElse filteredModifiers.MainKeyart Then
                    For Each image As TVDB.Model.Banner In Results.Banners.Where(Function(f) f IsNot Nothing AndAlso f.Type = TVDB.Model.BannerTyp.poster)
                        Dim img As New MediaContainers.Image With {
                            .Height = StringUtils.StringToSize(image.Dimension).Height.ToString,
                            .LongLang = If(image.Language IsNot Nothing, Localization.Languages.Get_Name_By_Alpha2(image.Language), String.Empty),
                            .Scraper = "TVDB",
                            .Season = image.Season,
                            .ShortLang = If(image.Language IsNot Nothing, image.Language, String.Empty),
                            .URLOriginal = String.Concat(_TVDBMirror.Address, "/banners/", image.BannerPath),
                            .URLThumb = If(Not String.IsNullOrEmpty(image.ThumbnailPath), String.Concat(_TVDBMirror.Address, "/banners/", image.ThumbnailPath), String.Empty),
                            .VoteAverage = CStr(image.Rating),
                            .VoteCount = image.RatingCount,
                            .Width = StringUtils.StringToSize(image.Dimension).Width.ToString
                        }
                        alImagesContainer.MainPosters.Add(img)
                    Next
                End If

                'SeasonPoster
                If filteredModifiers.SeasonPoster Then
                    For Each image As TVDB.Model.Banner In Results.Banners.Where(Function(f) f IsNot Nothing AndAlso f.Type = TVDB.Model.BannerTyp.season AndAlso Not String.IsNullOrEmpty(f.BannerPath) AndAlso Not f.BannerPath.Contains("seasonswide"))
                        Dim img As New MediaContainers.Image With {
                            .Height = "578",
                            .LongLang = If(image.Language IsNot Nothing, Localization.Languages.Get_Name_By_Alpha2(image.Language), String.Empty),
                            .Scraper = "TVDB",
                            .Season = image.Season,
                            .ShortLang = If(image.Language IsNot Nothing, image.Language, String.Empty),
                            .URLThumb = If(Not String.IsNullOrEmpty(image.ThumbnailPath), String.Concat(_TVDBMirror.Address, "/banners/", image.ThumbnailPath), String.Empty),
                            .URLOriginal = String.Concat(_TVDBMirror.Address, "/banners/", image.BannerPath),
                            .VoteAverage = CStr(image.Rating),
                            .VoteCount = image.RatingCount,
                            .Width = "400"
                        }
                        alImagesContainer.SeasonPosters.Add(img)
                    Next
                End If

            Catch ex As Exception When Not TypeOf ex Is OperationCanceledException
                _Logger.Error(ex, New StackFrame().GetMethod().Name)
            End Try

            Return alImagesContainer
        End Function

        Public Function GetImages_TVEpisode(ByVal tvdbId As Integer, ByVal iSeason As Integer, ByVal iEpisode As Integer, ByVal tEpisodeOrdering As Enums.EpisodeOrdering, ByVal filteredModifiers As Structures.ScrapeModifiers) As MediaContainers.SearchResultsContainer
            Return GetEpisodeArtwork(tvdbId, iSeason, iEpisode, tEpisodeOrdering,
                                     New Structures.ScrapeModifiers With {.EpisodePoster = filteredModifiers.EpisodePoster}, "en")
        End Function

        Friend Function GetEpisodeArtwork(tvdbId As Integer, iSeason As Integer, iEpisode As Integer, ordering As Enums.EpisodeOrdering,
                                          modifiers As Structures.ScrapeModifiers, language As String) As MediaContainers.SearchResultsContainer
            ThrowIfCancelled()
            If Not (modifiers.EpisodePoster OrElse modifiers.MainFanart) Then Return New MediaContainers.SearchResultsContainer

            Dim english = GetFullSeriesById(tvdbId, "en", modifiers.EpisodePoster, modifiers.MainFanart)
            Dim images = ProjectEpisodeImages(If(modifiers.EpisodePoster, english, Nothing), iSeason, iEpisode, ordering)
            If modifiers.MainFanart Then
                Dim fanartOnly As New Structures.ScrapeModifiers With {.MainFanart = True}
                Dim englishFanart = ProjectImages(english, fanartOnly, ordering).MainFanarts
                If HasLocalizedArchive(language) Then
                    images.MainFanarts = ProjectImages(GetFullSeriesById(tvdbId, language, False, True), fanartOnly, ordering).MainFanarts
                    MergeFallback(images.MainFanarts, englishFanart)
                Else
                    images.MainFanarts = englishFanart
                End If
            End If
            Return images
        End Function

        Private Function ProjectEpisodeImages(results As TVDBSeriesArchive, iSeason As Integer, iEpisode As Integer,
                                              tEpisodeOrdering As Enums.EpisodeOrdering) As MediaContainers.SearchResultsContainer
            Dim alImagesContainer As New MediaContainers.SearchResultsContainer
            If results Is Nothing Then Return alImagesContainer

            Try
                'EpisodePoster
                Dim ieEpisodes As IEnumerable(Of TVDB.Model.Episode) = Nothing
                Select Case tEpisodeOrdering
                    Case Enums.EpisodeOrdering.Absolute
                        ieEpisodes = Results.Episodes.Where(Function(f) f.AbsoluteNumber = iEpisode)
                    Case Enums.EpisodeOrdering.DVD
                        ieEpisodes = Results.Episodes.Where(Function(f) f.DVDSeason = iSeason AndAlso f.DVDEpisodeNumber = iEpisode)
                    Case Enums.EpisodeOrdering.Standard
                        ieEpisodes = Results.Episodes.Where(Function(f) f.SeasonNumber = iSeason And f.Number = iEpisode)
                End Select

                If ieEpisodes IsNot Nothing Then
                    For Each tEpisode As TVDB.Model.Episode In ieEpisodes.Where(Function(f) Not String.IsNullOrEmpty(f.PictureFilename))
                        ThrowIfCancelled()
                        Dim img As New MediaContainers.Image With {
                            .Episode = iEpisode,
                            .Height = CStr(tEpisode.ThumbHeight),
                            .LongLang = If(tEpisode.Language IsNot Nothing, Localization.Languages.Get_Name_By_Alpha2(tEpisode.Language), String.Empty),
                            .Scraper = "TVDB",
                            .Season = iSeason,
                            .ShortLang = If(tEpisode.Language IsNot Nothing, tEpisode.Language, String.Empty),
                            .URLOriginal = String.Concat(_TVDBMirror.Address, "/banners/", tEpisode.PictureFilename),
                            .URLThumb = If(Not String.IsNullOrEmpty(tEpisode.PictureFilename), String.Concat(_TVDBMirror.Address, "/banners/_cache/", tEpisode.PictureFilename), String.Empty),
                            .Width = CStr(tEpisode.ThumbWidth)
                        }
                        alImagesContainer.EpisodePosters.Add(img)
                    Next
                End If

            Catch ex As Exception When Not TypeOf ex Is OperationCanceledException
                _Logger.Error(ex, New StackFrame().GetMethod().Name)
            End Try

            Return alImagesContainer
        End Function


#End Region 'Methods

#Region "Nested Types"

        Private Structure Arguments

#Region "Fields"

            Dim Parameter As String
            Dim sType As String

#End Region 'Fields

        End Structure

        Private Structure Results

#Region "Fields"

            Dim Result As Object
            Dim ResultList As List(Of MediaContainers.Image)

#End Region 'Fields

        End Structure

#End Region 'Nested Types

    End Class

End Namespace
