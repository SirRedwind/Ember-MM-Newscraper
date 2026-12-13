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
            'get images for the content language
            Dim alImagesContainer = GetImages_TV(tvdbId, filteredModifiers, language, ordering)
            'get images english tagged images
            Dim lstEnglishImages = GetImages_TV(tvdbId, filteredModifiers, "en", ordering)
            alImagesContainer.EpisodePosters.AddRange(lstEnglishImages.EpisodePosters)
            alImagesContainer.MainBanners.AddRange(lstEnglishImages.MainBanners)
            alImagesContainer.MainFanarts.AddRange(lstEnglishImages.MainFanarts)
            alImagesContainer.MainPosters.AddRange(lstEnglishImages.MainPosters)
            alImagesContainer.SeasonBanners.AddRange(lstEnglishImages.SeasonBanners)
            alImagesContainer.SeasonPosters.AddRange(lstEnglishImages.SeasonPosters)
            Return alImagesContainer
        End Function
        Private Function GetFullSeriesById(ByVal tvdbId As Integer, ByVal language As String,
                                            ByVal includeEpisodes As Boolean, ByVal includeBanners As Boolean) As TVDBSeriesArchive
            ThrowIfCancelled()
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
        End Function

        Private Sub ThrowIfCancelled()
            If If(_cancellationPending?.Invoke(), False) Then Throw New OperationCanceledException()
        End Sub

        Private Function GetImages_TV(tvdbId As Integer, filteredModifiers As Structures.ScrapeModifiers, language As String,
                                      ordering As Enums.EpisodeOrdering) As MediaContainers.SearchResultsContainer
            Dim alImagesContainer As New MediaContainers.SearchResultsContainer

            Try
                Dim includeEpisodes = filteredModifiers.EpisodePoster
                Dim Results = GetFullSeriesById(tvdbId, language, includeEpisodes, True)
                If Results Is Nothing Then
                    _Logger.Warn(String.Format("[TVDB_Image] [GetImages_TV] [Abort] No result for TVDB ID {0}", tvdbId))
                    Return alImagesContainer
                End If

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
            Dim alImagesContainer As New MediaContainers.SearchResultsContainer

            Try
                If Not filteredModifiers.EpisodePoster Then Return alImagesContainer

                Dim Results = GetFullSeriesById(tvdbId, "en", True, False)
                If Results Is Nothing Then
                    _Logger.Warn(String.Format("[TVDB_Image] [GetImages_TVEpisode] [Abort] No result for TVDB ID {0}", tvdbId))
                    Return alImagesContainer
                End If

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
