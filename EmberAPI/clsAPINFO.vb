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

Imports NLog
Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions
Imports System.Xml.Serialization

Public Class NFO

#Region "Fields"

    Shared logger As Logger = LogManager.GetCurrentClassLogger()

#End Region

#Region "Methods"
    ''' <summary>
    ''' Returns the "merged" result of each data scraper results
    ''' </summary>
    ''' <param name="DBMovie">Movie to be scraped</param>
    ''' <param name="ScrapedList"><c>List(Of MediaContainers.Movie)</c> which contains unfiltered results of each data scraper</param>
    ''' <returns>The scrape result of movie (after applying various global scraper settings here)</returns>
    ''' <remarks>
    ''' This is used to determine the result of data scraping by going through all scraperesults of every data scraper and applying global data scraper settings here!
    ''' 
    ''' 2014/09/01 Cocotus - First implementation: Moved all global lock settings in various data scrapers to this function, only apply them once and not in every data scraper module! Should be more maintainable!
    ''' </remarks>
    Public Shared Function MergeDataScraperResults_Movie(ByVal DBMovie As Database.DBElement, ByVal ScrapedList As List(Of MediaContainers.Movie), ByVal ScrapeType As Enums.ScrapeType, ByVal ScrapeOptions As Structures.ScrapeOptions) As Database.DBElement

        'A ratings lock protects the existing list while allowing an empty list to be filled by multiple providers.
        Dim preserveRatings = Master.eSettings.MovieLockRating AndAlso DBMovie.Movie.RatingsSpecified

        'protects the first scraped result against overwriting
        Dim new_Actors As Boolean = False
        Dim new_Certification As Boolean = False
        Dim new_CollectionID As Boolean = False
        Dim new_Collections As Boolean = False
        Dim new_Countries As Boolean = False
        Dim new_Credits As Boolean = False
        Dim new_Directors As Boolean = False
        Dim new_Genres As Boolean = False
        Dim new_MPAA As Boolean = False
        Dim new_OriginalTitle As Boolean = False
        Dim new_Outline As Boolean = False
        Dim new_Plot As Boolean = False
        Dim new_Premiered As Boolean = False
        Dim new_Runtime As Boolean = False
        Dim new_Studio As Boolean = False
        Dim new_Tagline As Boolean = False
        Dim new_Title As Boolean = False
        Dim new_Top250 As Boolean = False
        Dim new_Trailer As Boolean = False
        Dim new_UserRating As Boolean = False

        For Each scrapedmovie In ScrapedList

            'UniqueIDs
            If scrapedmovie.UniqueIDsSpecified Then
                DBMovie.Movie.UniqueIDs.AddRange(scrapedmovie.UniqueIDs)
            End If

            'Actors
            If (Not DBMovie.Movie.ActorsSpecified OrElse Not Master.eSettings.MovieLockActors) AndAlso ScrapeOptions.bMainActors AndAlso
                scrapedmovie.ActorsSpecified AndAlso Master.eSettings.MovieScraperCast AndAlso Not new_Actors Then

                If Master.eSettings.MovieScraperCastWithImgOnly Then
                    FilterOnlyPersonsWithImage(scrapedmovie.Actors)
                End If

                FilterCountLimit(Master.eSettings.MovieScraperCastLimit, scrapedmovie.Actors)

                'added check if there's any actors left to add, if not then try with results of following scraper...
                If scrapedmovie.ActorsSpecified Then
                    ReorderPersons(scrapedmovie.Actors)
                    DBMovie.Movie.Actors = scrapedmovie.Actors
                    new_Actors = True
                End If

            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperCast AndAlso Not Master.eSettings.MovieLockActors Then
                DBMovie.Movie.Actors.Clear()
            End If

            'Certification
            If (Not DBMovie.Movie.CertificationsSpecified OrElse Not Master.eSettings.MovieLockCert) AndAlso ScrapeOptions.bMainCertifications AndAlso
                scrapedmovie.CertificationsSpecified AndAlso Master.eSettings.MovieScraperCert AndAlso Not new_Certification Then

                If Master.eSettings.MovieScraperCertCountry = Master.eLang.All Then
                    DBMovie.Movie.Certifications = scrapedmovie.Certifications
                    new_Certification = True
                Else
                    Dim Country = Localization.Countries.Items.FirstOrDefault(Function(l) l.Alpha2 = Master.eSettings.MovieScraperCertCountry)
                    If Country IsNot Nothing AndAlso Country.Name IsNot Nothing AndAlso Not String.IsNullOrEmpty(Country.Name) Then
                        For Each tCert In scrapedmovie.Certifications
                            If tCert.StartsWith(Country.Name) Then
                                DBMovie.Movie.Certifications.Clear()
                                DBMovie.Movie.Certifications.Add(tCert)
                                new_Certification = True
                                Exit For
                            End If
                        Next
                    Else
                        logger.Error("Movie Certification Language (Limit) not found. Please check your settings!")
                    End If
                End If
                APIXML.CertificationMapping.RunMapping(DBMovie.Movie.Certifications)
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperCert AndAlso Not Master.eSettings.MovieLockCert Then
                DBMovie.Movie.Certifications.Clear()
            End If

            'Credits
            If (Not DBMovie.Movie.CreditsSpecified OrElse Not Master.eSettings.MovieLockCredits) AndAlso
                scrapedmovie.CreditsSpecified AndAlso Master.eSettings.MovieScraperCredits AndAlso Not new_Credits Then
                DBMovie.Movie.Credits = scrapedmovie.Credits
                new_Credits = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperCredits AndAlso Not Master.eSettings.MovieLockCredits Then
                DBMovie.Movie.Credits.Clear()
            End If

            'Collection ID
            If (Not DBMovie.Movie.UniqueIDs.TMDbCollectionIdSpecified OrElse Not Master.eSettings.MovieLockCollectionID) AndAlso ScrapeOptions.bMainCollectionID AndAlso
                scrapedmovie.UniqueIDs.TMDbCollectionIdSpecified AndAlso Master.eSettings.MovieScraperCollectionID AndAlso Not new_CollectionID Then
                DBMovie.Movie.UniqueIDs.TMDbCollectionId = scrapedmovie.UniqueIDs.TMDbCollectionId
                new_CollectionID = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperCollectionID AndAlso Not Master.eSettings.MovieLockCollectionID Then
                DBMovie.Movie.UniqueIDs.TMDbCollectionId = -1
            End If

            'Collections
            If (Not DBMovie.Movie.SetsSpecified OrElse Not Master.eSettings.MovieLockCollections) AndAlso
                scrapedmovie.SetsSpecified AndAlso Master.eSettings.MovieScraperCollectionsAuto AndAlso Not new_Collections Then
                DBMovie.Movie.Sets.Items.Clear()
                For Each movieset In scrapedmovie.Sets.Items
                    If Not String.IsNullOrEmpty(movieset.Title) Then
                        For Each sett As AdvancedSettingsSetting In AdvancedSettings.GetAllSettings.Where(Function(y) y.Name.StartsWith("MovieSetTitleRenamer:"))
                            movieset.Title = movieset.Title.Replace(sett.Name.Substring(21), sett.Value)
                        Next
                    End If
                Next
                DBMovie.Movie.Sets.AddRange(scrapedmovie.Sets)
                new_Collections = True
            End If

            'Countries
            If (Not DBMovie.Movie.CountriesSpecified OrElse Not Master.eSettings.MovieLockCountry) AndAlso ScrapeOptions.bMainCountries AndAlso
                scrapedmovie.CountriesSpecified AndAlso Master.eSettings.MovieScraperCountry AndAlso Not new_Countries Then

                FilterCountLimit(Master.eSettings.MovieScraperCountryLimit, scrapedmovie.Countries)

                DBMovie.Movie.Countries = scrapedmovie.Countries
                APIXML.CountryMapping.RunMapping(DBMovie.Movie.Countries)
                new_Countries = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperCountry AndAlso Not Master.eSettings.MovieLockCountry Then
                DBMovie.Movie.Countries.Clear()
            End If

            'Directors
            If (Not DBMovie.Movie.DirectorsSpecified OrElse Not Master.eSettings.MovieLockDirector) AndAlso ScrapeOptions.bMainDirectors AndAlso
                scrapedmovie.DirectorsSpecified AndAlso Master.eSettings.MovieScraperDirector AndAlso Not new_Directors Then
                DBMovie.Movie.Directors = scrapedmovie.Directors
                new_Directors = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperDirector AndAlso Not Master.eSettings.MovieLockDirector Then
                DBMovie.Movie.Directors.Clear()
            End If

            'Genres
            If (Not DBMovie.Movie.GenresSpecified OrElse Not Master.eSettings.MovieLockGenre) AndAlso ScrapeOptions.bMainGenres AndAlso
                scrapedmovie.GenresSpecified AndAlso Master.eSettings.MovieScraperGenre AndAlso Not new_Genres Then

                APIXML.GenreMapping.RunMapping(scrapedmovie.Genres)

                FilterCountLimit(Master.eSettings.MovieScraperGenreLimit, scrapedmovie.Genres)

                DBMovie.Movie.Genres = scrapedmovie.Genres
                new_Genres = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperGenre AndAlso Not Master.eSettings.MovieLockGenre Then
                DBMovie.Movie.Genres.Clear()
            End If

            'MPAA
            If (Not DBMovie.Movie.MPAASpecified OrElse Not Master.eSettings.MovieLockMPAA) AndAlso ScrapeOptions.bMainMPAA AndAlso
                scrapedmovie.MPAASpecified AndAlso Master.eSettings.MovieScraperMPAA AndAlso Not new_MPAA Then
                DBMovie.Movie.MPAA = scrapedmovie.MPAA
                new_MPAA = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperMPAA AndAlso Not Master.eSettings.MovieLockMPAA Then
                DBMovie.Movie.MPAA = String.Empty
            End If

            'Original language
            If Not DBMovie.Movie.OriginalLanguageSpecified Then DBMovie.Movie.OriginalLanguage = scrapedmovie.OriginalLanguage

            'Originaltitle
            If (Not DBMovie.Movie.OriginalTitleSpecified OrElse Not Master.eSettings.MovieLockOriginalTitle) AndAlso ScrapeOptions.bMainOriginalTitle AndAlso
                scrapedmovie.OriginalTitleSpecified AndAlso Master.eSettings.MovieScraperOriginalTitle AndAlso Not new_OriginalTitle Then
                DBMovie.Movie.OriginalTitle = scrapedmovie.OriginalTitle
                new_OriginalTitle = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperOriginalTitle AndAlso Not Master.eSettings.MovieLockOriginalTitle Then
                DBMovie.Movie.OriginalTitle = String.Empty
            End If

            'Outline
            If (Not DBMovie.Movie.OutlineSpecified OrElse Not Master.eSettings.MovieLockOutline) AndAlso ScrapeOptions.bMainOutline AndAlso
                scrapedmovie.OutlineSpecified AndAlso Master.eSettings.MovieScraperOutline AndAlso Not new_Outline Then
                DBMovie.Movie.Outline = scrapedmovie.Outline
                new_Outline = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperOutline AndAlso Not Master.eSettings.MovieLockOutline Then
                DBMovie.Movie.Outline = String.Empty
            End If
            'check if brackets should be removed...
            If Master.eSettings.MovieScraperCleanPlotOutline Then
                DBMovie.Movie.Outline = StringUtils.RemoveBrackets(DBMovie.Movie.Outline)
            End If

            'Plot
            If (Not DBMovie.Movie.PlotSpecified OrElse Not Master.eSettings.MovieLockPlot) AndAlso ScrapeOptions.bMainPlot AndAlso
                scrapedmovie.PlotSpecified AndAlso Master.eSettings.MovieScraperPlot AndAlso Not new_Plot Then
                DBMovie.Movie.Plot = scrapedmovie.Plot
                new_Plot = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperPlot AndAlso Not Master.eSettings.MovieLockPlot Then
                DBMovie.Movie.Plot = String.Empty
            End If
            'check if brackets should be removed...
            If Master.eSettings.MovieScraperCleanPlotOutline Then
                DBMovie.Movie.Plot = StringUtils.RemoveBrackets(DBMovie.Movie.Plot)
            End If

            'Premiered
            If (Not DBMovie.Movie.PremieredSpecified OrElse Not Master.eSettings.MovieLockPremiered) AndAlso ScrapeOptions.bMainPremiered AndAlso
                scrapedmovie.PremieredSpecified AndAlso Master.eSettings.MovieScraperPremiered AndAlso Not new_Premiered Then
                DBMovie.Movie.Premiered = NumUtils.DateToISO8601Date(scrapedmovie.Premiered)
                new_Premiered = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperPremiered AndAlso Not Master.eSettings.MovieLockPremiered Then
                DBMovie.Movie.Premiered = String.Empty
            End If

            'Ratings
            If Not preserveRatings AndAlso ScrapeOptions.bMainRating AndAlso scrapedmovie.RatingsSpecified AndAlso Master.eSettings.MovieScraperRating Then
                'remove old entries that cannot be assigned to a source
                DBMovie.Movie.Ratings.Items.RemoveAll(Function(f) f.Type = "default")
                'add new ratings
                DBMovie.Movie.Ratings.AddRange(scrapedmovie.Ratings)
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperRating AndAlso Not Master.eSettings.MovieLockRating Then
                DBMovie.Movie.Ratings.Items.Clear()
            End If

            'Studios
            If (Not DBMovie.Movie.StudiosSpecified OrElse Not Master.eSettings.MovieLockStudio) AndAlso ScrapeOptions.bMainStudios AndAlso
                scrapedmovie.StudiosSpecified AndAlso Master.eSettings.MovieScraperStudio AndAlso Not new_Studio Then
                DBMovie.Movie.Studios.Clear()

                Dim _studios As New List(Of String)
                _studios.AddRange(scrapedmovie.Studios)
                APIXML.StudioMapping.RunMapping(_studios)

                If Master.eSettings.MovieScraperStudioWithImgOnly Then
                    For i = _studios.Count - 1 To 0 Step -1
                        If APIXML.StudioIcons.ContainsKey(_studios.Item(i).ToLower) = False Then
                            _studios.RemoveAt(i)
                        End If
                    Next
                End If

                FilterCountLimit(Master.eSettings.MovieScraperStudioLimit, _studios)

                DBMovie.Movie.Studios.AddRange(_studios)
                'added check if there's any studios left to add, if not then try with results of following scraper...
                If _studios.Count > 0 Then
                    new_Studio = True
                End If

            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperStudio AndAlso Not Master.eSettings.MovieLockStudio Then
                DBMovie.Movie.Studios.Clear()
            End If

            'Tagline
            If (Not DBMovie.Movie.TaglineSpecified OrElse Not Master.eSettings.MovieLockTagline) AndAlso ScrapeOptions.bMainTagline AndAlso
                scrapedmovie.TaglineSpecified AndAlso Master.eSettings.MovieScraperTagline AndAlso Not new_Tagline Then
                DBMovie.Movie.Tagline = scrapedmovie.Tagline
                new_Tagline = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperTagline AndAlso Not Master.eSettings.MovieLockTagline Then
                DBMovie.Movie.Tagline = String.Empty
            End If

            'Title
            If (Not DBMovie.Movie.TitleSpecified OrElse Not Master.eSettings.MovieLockTitle) AndAlso ScrapeOptions.bMainTitle AndAlso
                scrapedmovie.TitleSpecified AndAlso Master.eSettings.MovieScraperTitle AndAlso Not new_Title Then
                DBMovie.Movie.Title = scrapedmovie.Title
                new_Title = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperTitle AndAlso Not Master.eSettings.MovieLockTitle Then
                DBMovie.Movie.Title = String.Empty
            End If

            'Top250 (special handling: no check if "scrapedmovie.Top250Specified" and only set "new_Top250 = True" if a value over 0 has been set)
            If (Not DBMovie.Movie.Top250Specified OrElse Not Master.eSettings.MovieLockTop250) AndAlso ScrapeOptions.bMainTop250 AndAlso
                Master.eSettings.MovieScraperTop250 AndAlso Not new_Top250 Then
                DBMovie.Movie.Top250 = scrapedmovie.Top250
                new_Top250 = If(scrapedmovie.Top250Specified, True, False)
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperTop250 AndAlso Not Master.eSettings.MovieLockTop250 Then
                DBMovie.Movie.Top250 = 0
            End If

            'Trailer
            If (Not DBMovie.Movie.TrailerSpecified OrElse Not Master.eSettings.MovieLockTrailer) AndAlso ScrapeOptions.bMainTrailer AndAlso
                scrapedmovie.TrailerSpecified AndAlso Master.eSettings.MovieScraperTrailer AndAlso Not new_Trailer Then
                If Master.eSettings.MovieScraperXBMCTrailerFormat AndAlso YouTube.UrlUtils.IsYouTubeUrl(scrapedmovie.Trailer) Then
                    DBMovie.Movie.Trailer = StringUtils.ConvertFromYouTubeURLToKodiTrailerFormat(scrapedmovie.Trailer)
                Else
                    DBMovie.Movie.Trailer = scrapedmovie.Trailer
                End If
                new_Trailer = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperTrailer AndAlso Not Master.eSettings.MovieLockTrailer Then
                DBMovie.Movie.Trailer = String.Empty
            End If

            'User Rating
            If (Not DBMovie.Movie.UserRatingSpecified OrElse Not Master.eSettings.MovieLockUserRating) AndAlso ScrapeOptions.bMainUserRating AndAlso
                scrapedmovie.UserRatingSpecified AndAlso Master.eSettings.MovieScraperUserRating AndAlso Not new_UserRating Then
                DBMovie.Movie.UserRating = scrapedmovie.UserRating
                new_UserRating = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperUserRating AndAlso Not Master.eSettings.MovieLockUserRating Then
                DBMovie.Movie.UserRating = 0
            End If

            'Runtime
            If (Not DBMovie.Movie.RuntimeSpecified OrElse Not Master.eSettings.MovieLockRuntime) AndAlso ScrapeOptions.bMainRuntime AndAlso
                scrapedmovie.RuntimeSpecified AndAlso Master.eSettings.MovieScraperRuntime AndAlso Not new_Runtime Then
                DBMovie.Movie.Runtime = scrapedmovie.Runtime
                new_Runtime = True
            ElseIf Master.eSettings.MovieScraperCleanFields AndAlso Not Master.eSettings.MovieScraperRuntime AndAlso Not Master.eSettings.MovieLockRuntime Then
                DBMovie.Movie.Runtime = String.Empty
            End If

        Next

        'Certification for MPAA
        If DBMovie.Movie.CertificationsSpecified AndAlso Master.eSettings.MovieScraperCertForMPAA AndAlso
            (Not Master.eSettings.MovieScraperCertForMPAAFallback AndAlso (Not DBMovie.Movie.MPAASpecified OrElse Not Master.eSettings.MovieLockMPAA) OrElse
             Not new_MPAA AndAlso (Not DBMovie.Movie.MPAASpecified OrElse Not Master.eSettings.MovieLockMPAA)) Then

            Dim tmpstring As String = String.Empty
            tmpstring = If(Master.eSettings.MovieScraperCertCountry = "us", StringUtils.USACertToMPAA(String.Join(" / ", DBMovie.Movie.Certifications.ToArray)), If(Master.eSettings.MovieScraperCertOnlyValue, String.Join(" / ", DBMovie.Movie.Certifications.ToArray).Split(Convert.ToChar(":"))(1), String.Join(" / ", DBMovie.Movie.Certifications.ToArray)))
            'only update DBMovie if scraped result is not empty/nothing!
            If Not String.IsNullOrEmpty(tmpstring) Then
                DBMovie.Movie.MPAA = tmpstring
            End If
        End If

        'MPAA value if MPAA is not available
        If Not DBMovie.Movie.MPAASpecified AndAlso Not String.IsNullOrEmpty(Master.eSettings.MovieScraperMPAANotRated) Then
            DBMovie.Movie.MPAA = Master.eSettings.MovieScraperMPAANotRated
        End If

        'OriginalTitle as Title
        If (Not DBMovie.Movie.TitleSpecified OrElse Not Master.eSettings.MovieLockTitle) AndAlso (Master.eSettings.MovieScraperOriginalTitleAsTitle OrElse DBMovie.Source.UseOriginalTitle) AndAlso DBMovie.Movie.OriginalTitleSpecified Then
            DBMovie.Movie.Title = DBMovie.Movie.OriginalTitle
        End If

        'Plot in the second language, only if no scraper has one in the language of the movie
        If Not DBMovie.Movie.PlotSpecified AndAlso ScrapeOptions.bMainPlot AndAlso Master.eSettings.MovieScraperPlot Then
            Dim second = ScrapedList.FirstOrDefault(Function(f) Not String.IsNullOrEmpty(f.PlotInSecondLanguage))
            If second IsNot Nothing Then DBMovie.Movie.Plot = If(Master.eSettings.MovieScraperCleanPlotOutline, StringUtils.RemoveBrackets(second.PlotInSecondLanguage), second.PlotInSecondLanguage)
        End If

        'Plot for Outline
        If ((Not DBMovie.Movie.OutlineSpecified OrElse Not Master.eSettings.MovieLockOutline) AndAlso Master.eSettings.MovieScraperPlotForOutline AndAlso Not Master.eSettings.MovieScraperPlotForOutlineIfEmpty) OrElse
            (Not DBMovie.Movie.OutlineSpecified AndAlso Master.eSettings.MovieScraperPlotForOutline AndAlso Master.eSettings.MovieScraperPlotForOutlineIfEmpty) Then
            DBMovie.Movie.Outline = StringUtils.ShortenOutline(DBMovie.Movie.Plot, Master.eSettings.MovieScraperOutlineLimit)
        End If

        'sort Ratings by Default and Type (name)
        If Not preserveRatings Then DBMovie.Movie.Ratings.Items.Sort()

        'sort UniqueIds by Default and Type (name)
        DBMovie.Movie.UniqueIDs.Items.Sort()

        'fallback for title if title is empty
        If Not DBMovie.Movie.TitleSpecified Then
            DBMovie.Movie.Title = StringUtils.FilterTitleFromPath_Movie(DBMovie.Filename, DBMovie.IsSingle, DBMovie.Source.UseFolderName)
        End If

        Return DBMovie
    End Function

    Public Shared Function MergeDataScraperResults_MovieSet(ByVal DBMovieSet As Database.DBElement, ByVal ScrapedList As List(Of MediaContainers.Movieset), ByVal ScrapeType As Enums.ScrapeType, ByVal ScrapeOptions As Structures.ScrapeOptions) As Database.DBElement

        'protects the first scraped result against overwriting
        Dim new_Plot As Boolean = False
        Dim new_Title As Boolean = False

        For Each scrapedmovieset In ScrapedList

            'UniqueIDs
            If scrapedmovieset.UniqueIDsSpecified Then
                DBMovieSet.MovieSet.UniqueIDs.AddRange(scrapedmovieset.UniqueIDs)
            End If

            'Plot
            If (Not DBMovieSet.MovieSet.PlotSpecified OrElse Not Master.eSettings.MovieSetLockPlot) AndAlso ScrapeOptions.bMainPlot AndAlso
                scrapedmovieset.PlotSpecified AndAlso Master.eSettings.MovieSetScraperPlot AndAlso Not new_Plot Then
                DBMovieSet.MovieSet.Plot = scrapedmovieset.Plot
                new_Plot = True
                'ElseIf Master.eSettings.MovieSetScraperCleanFields AndAlso Not Master.eSettings.MovieSetScraperPlot AndAlso Not Master.eSettings.MovieSetLockPlot Then
                '    DBMovieSet.MovieSet.Plot = String.Empty
            End If

            'Title
            If (Not DBMovieSet.MovieSet.TitleSpecified OrElse Not Master.eSettings.MovieSetLockTitle) AndAlso ScrapeOptions.bMainTitle AndAlso
                 scrapedmovieset.TitleSpecified AndAlso Master.eSettings.MovieSetScraperTitle AndAlso Not new_Title Then
                DBMovieSet.MovieSet.Title = scrapedmovieset.Title
                new_Title = True
                'ElseIf Master.eSettings.MovieSetScraperCleanFields AndAlso Not Master.eSettings.MovieSetScraperTitle AndAlso Not Master.eSettings.MovieSetLockTitle Then
                '    DBMovieSet.MovieSet.Title = String.Empty
            End If
        Next

        'set Title
        For Each sett As AdvancedSettingsSetting In AdvancedSettings.GetAllSettings.Where(Function(y) y.Name.StartsWith("MovieSetTitleRenamer:"))
            DBMovieSet.MovieSet.Title = DBMovieSet.MovieSet.Title.Replace(sett.Name.Substring(21), sett.Value)
        Next

        'sort UniqueIds by Default and Type (name)
        DBMovieSet.MovieSet.UniqueIDs.Items.Sort()

        'fallback for title if title is empty
        If Not DBMovieSet.MovieSet.TitleSpecified Then
            DBMovieSet.MovieSet.Title = "No Title (ERROR)"
        End If

        Return DBMovieSet
    End Function
    ''' <summary>
    ''' Returns the "merged" result of each data scraper results
    ''' </summary>
    ''' <param name="DBTV">TV Show to be scraped</param>
    ''' <param name="ScrapedList"><c>List(Of MediaContainers.TVShow)</c> which contains unfiltered results of each data scraper</param>
    ''' <returns>The scrape result of movie (after applying various global scraper settings here)</returns>
    ''' <remarks>
    ''' This is used to determine the result of data scraping by going through all scraperesults of every data scraper and applying global data scraper settings here!
    ''' 
    ''' 2014/09/01 Cocotus - First implementation: Moved all global lock settings in various data scrapers to this function, only apply them once and not in every data scraper module! Should be more maintainable!
    ''' </remarks>
    Public Shared Function MergeDataScraperResults_TV(ByVal DBTV As Database.DBElement, ByVal ScrapedList As List(Of MediaContainers.TVShow), ByVal ScrapeType As Enums.ScrapeType, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal withEpisodes As Boolean) As Database.DBElement
        Return MergeDataScraperResults_TV(DBTV, ScrapedList, ScrapeType, ScrapeOptions, withEpisodes, False, Nothing)
    End Function

    Friend Shared Function MergeDataScraperResults_TV(DBTV As Database.DBElement, ScrapedList As List(Of MediaContainers.TVShow),
                                                       ScrapeType As Enums.ScrapeType, ScrapeOptions As Structures.ScrapeOptions,
                                                       withEpisodes As Boolean, allowVerifiedEpisodeText As Boolean,
                                                       cancellationPending As Func(Of Boolean)) As Database.DBElement
        Dim preserveRatings = Master.eSettings.TVLockShowRating AndAlso DBTV.TVShow.RatingsSpecified
        Dim applyEpisodeText = allowVerifiedEpisodeText AndAlso Master.eSettings.TVChildScraperApplyVerifiedMerge
        Dim episodeEvaluation = If(withEpisodes AndAlso (ScrapeOptions.bEpisodeTitle OrElse ScrapeOptions.bEpisodePlot) AndAlso
            (applyEpisodeText OrElse (logger.IsTraceEnabled AndAlso Master.eSettings.TVShowScraperMergePreview)),
            New TVEpisodeMergePreview.WholeShowEvaluation(DBTV.TVShow, ScrapedList, applyEpisodeText, cancellationPending), Nothing)

        'protects the first scraped result against overwriting
        Dim new_Actors As Boolean = False
        Dim new_Certification As Boolean = False
        Dim new_Creators As Boolean = False
        Dim new_Countries As Boolean = False
        Dim new_Credits As Boolean = False
        Dim new_Genres As Boolean = False
        Dim new_MPAA As Boolean = False
        Dim new_OriginalTitle As Boolean = False
        Dim new_Plot As Boolean = False
        Dim new_Premiered As Boolean = False
        Dim new_Runtime As Boolean = False
        Dim new_Status As Boolean = False
        Dim new_Studio As Boolean = False
        Dim new_Tagline As Boolean = False
        Dim new_Title As Boolean = False
        Dim new_UserRating As Boolean = False

        Dim KnownSeasonsIndex As New List(Of Integer)

        For Each scrapedshow In ScrapedList

            'UniqueIDs
            If scrapedshow.UniqueIDsSpecified Then
                DBTV.TVShow.UniqueIDs.AddRange(scrapedshow.UniqueIDs)
            End If

            'Actors
            If (Not DBTV.TVShow.ActorsSpecified OrElse Not Master.eSettings.TVLockShowActors) AndAlso ScrapeOptions.bMainActors AndAlso
                scrapedshow.ActorsSpecified AndAlso Master.eSettings.TVScraperShowActors AndAlso Not new_Actors Then

                If Master.eSettings.TVScraperCastWithImgOnly Then
                    FilterOnlyPersonsWithImage(scrapedshow.Actors)
                End If
                FilterCountLimit(Master.eSettings.TVScraperShowActorsLimit, scrapedshow.Actors)
                'added check if there's any actors left to add, if not then try with results of following scraper...
                If scrapedshow.ActorsSpecified Then
                    ReorderPersons(scrapedshow.Actors)
                    DBTV.TVShow.Actors = scrapedshow.Actors
                    new_Actors = True
                End If
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowActors AndAlso Not Master.eSettings.TVLockShowActors Then
                DBTV.TVShow.Actors.Clear()
            End If

            'Certification
            If (Not DBTV.TVShow.CertificationsSpecified OrElse Not Master.eSettings.TVLockShowCert) AndAlso ScrapeOptions.bMainCertifications AndAlso
                scrapedshow.CertificationsSpecified AndAlso Master.eSettings.TVScraperShowCert AndAlso Not new_Certification Then

                If Master.eSettings.TVScraperShowCertCountry = Master.eLang.All Then
                    DBTV.TVShow.Certifications = scrapedshow.Certifications
                    new_Certification = True
                Else
                    Dim Country = Localization.Countries.Items.FirstOrDefault(Function(l) l.Alpha2 = Master.eSettings.TVScraperShowCertCountry)
                    If Country IsNot Nothing AndAlso Country.Name IsNot Nothing AndAlso Not String.IsNullOrEmpty(Country.Name) Then
                        For Each tCert In scrapedshow.Certifications
                            If tCert.StartsWith(Country.Name) Then
                                DBTV.TVShow.Certifications.Clear()
                                DBTV.TVShow.Certifications.Add(tCert)
                                new_Certification = True
                                Exit For
                            End If
                        Next
                    Else
                        logger.Error("TV Show Certification Language (Limit) not found. Please check your settings!")
                    End If
                End If
                APIXML.CertificationMapping.RunMapping(DBTV.TVShow.Certifications)
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowCert AndAlso Not Master.eSettings.TVLockShowCert Then
                DBTV.TVShow.Certifications.Clear()
            End If

            'Creators
            If (Not DBTV.TVShow.CreatorsSpecified OrElse Not Master.eSettings.TVLockShowCreators) AndAlso ScrapeOptions.bMainCreators AndAlso
                scrapedshow.CreatorsSpecified AndAlso Master.eSettings.TVScraperShowCreators AndAlso Not new_Creators Then
                DBTV.TVShow.Creators = scrapedshow.Creators
                new_Creators = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowCreators AndAlso Not Master.eSettings.TVLockShowCreators Then
                DBTV.TVShow.Creators.Clear()
            End If

            'Countries
            If (Not DBTV.TVShow.CountriesSpecified OrElse Not Master.eSettings.TVLockShowCountry) AndAlso ScrapeOptions.bMainCountries AndAlso
                scrapedshow.CountriesSpecified AndAlso Master.eSettings.TVScraperShowCountry AndAlso Not new_Countries Then

                FilterCountLimit(Master.eSettings.TVScraperShowCountryLimit, scrapedshow.Countries)

                DBTV.TVShow.Countries = scrapedshow.Countries
                APIXML.CountryMapping.RunMapping(DBTV.TVShow.Countries)
                new_Countries = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowCountry AndAlso Not Master.eSettings.TVLockShowCountry Then
                DBTV.TVShow.Countries.Clear()
            End If

            'EpisodeGuideURL
            If ScrapeOptions.bMainEpisodeGuide AndAlso scrapedshow.EpisodeGuideSpecified AndAlso Master.eSettings.TVScraperShowEpiGuideURL Then
                DBTV.TVShow.EpisodeGuide = scrapedshow.EpisodeGuide
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowEpiGuideURL Then
                DBTV.TVShow.EpisodeGuide = New MediaContainers.EpisodeGuide
            End If

            'Genres
            If (Not DBTV.TVShow.GenresSpecified OrElse Not Master.eSettings.TVLockShowGenre) AndAlso ScrapeOptions.bMainGenres AndAlso
                scrapedshow.GenresSpecified AndAlso Master.eSettings.TVScraperShowGenre AndAlso Not new_Genres Then

                APIXML.GenreMapping.RunMapping(scrapedshow.Genres)

                FilterCountLimit(Master.eSettings.TVScraperShowGenreLimit, scrapedshow.Genres)

                DBTV.TVShow.Genres = scrapedshow.Genres
                new_Genres = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowGenre AndAlso Not Master.eSettings.TVLockShowGenre Then
                DBTV.TVShow.Genres.Clear()
            End If

            'MPAA
            If (Not DBTV.TVShow.MPAASpecified OrElse Not Master.eSettings.TVLockShowMPAA) AndAlso ScrapeOptions.bMainMPAA AndAlso
              scrapedshow.MPAASpecified AndAlso Master.eSettings.TVScraperShowMPAA AndAlso Not new_MPAA Then
                DBTV.TVShow.MPAA = scrapedshow.MPAA
                new_MPAA = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowMPAA AndAlso Not Master.eSettings.TVLockShowMPAA Then
                DBTV.TVShow.MPAA = String.Empty
            End If

            'Original language
            If Not DBTV.TVShow.OriginalLanguageSpecified Then DBTV.TVShow.OriginalLanguage = scrapedshow.OriginalLanguage

            'Originaltitle
            If (Not DBTV.TVShow.OriginalTitleSpecified OrElse Not Master.eSettings.TVLockShowOriginalTitle) AndAlso ScrapeOptions.bMainOriginalTitle AndAlso
                scrapedshow.OriginalTitleSpecified AndAlso Master.eSettings.TVScraperShowOriginalTitle AndAlso Not new_OriginalTitle Then
                DBTV.TVShow.OriginalTitle = scrapedshow.OriginalTitle
                new_OriginalTitle = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowOriginalTitle AndAlso Not Master.eSettings.TVLockShowOriginalTitle Then
                DBTV.TVShow.OriginalTitle = String.Empty
            End If

            'Plot
            If (Not DBTV.TVShow.PlotSpecified OrElse Not Master.eSettings.TVLockShowPlot) AndAlso ScrapeOptions.bMainPlot AndAlso
                 scrapedshow.PlotSpecified AndAlso Master.eSettings.TVScraperShowPlot AndAlso Not new_Plot Then
                DBTV.TVShow.Plot = scrapedshow.Plot
                new_Plot = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowPlot AndAlso Not Master.eSettings.TVLockShowPlot Then
                DBTV.TVShow.Plot = String.Empty
            End If

            'Premiered
            If (Not DBTV.TVShow.PremieredSpecified OrElse Not Master.eSettings.TVLockShowPremiered) AndAlso ScrapeOptions.bMainPremiered AndAlso
                scrapedshow.PremieredSpecified AndAlso Master.eSettings.TVScraperShowPremiered AndAlso Not new_Premiered Then
                DBTV.TVShow.Premiered = NumUtils.DateToISO8601Date(scrapedshow.Premiered)
                new_Premiered = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowPremiered AndAlso Not Master.eSettings.TVLockShowPremiered Then
                DBTV.TVShow.Premiered = String.Empty
            End If

            'Ratings
            If Not preserveRatings AndAlso ScrapeOptions.bMainRating AndAlso scrapedshow.RatingsSpecified AndAlso Master.eSettings.TVScraperShowRating Then
                'remove old entries that cannot be assigned to a source
                DBTV.TVShow.Ratings.Items.RemoveAll(Function(f) f.Type = "default")
                'add new ratings
                DBTV.TVShow.Ratings.AddRange(scrapedshow.Ratings)
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowRating AndAlso Not Master.eSettings.TVLockShowRating Then
                DBTV.TVShow.Ratings.Items.Clear()
            End If

            'Runtime
            If (Not DBTV.TVShow.RuntimeSpecified OrElse Not Master.eSettings.TVLockShowRuntime) AndAlso ScrapeOptions.bMainRuntime AndAlso
                scrapedshow.RuntimeSpecified AndAlso Master.eSettings.TVScraperShowRuntime AndAlso Not new_Runtime Then
                DBTV.TVShow.Runtime = scrapedshow.Runtime
                new_Runtime = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowRuntime AndAlso Not Master.eSettings.TVLockShowRuntime Then
                DBTV.TVShow.Runtime = String.Empty
            End If


            'Status
            If (DBTV.TVShow.StatusSpecified OrElse Not Master.eSettings.TVLockShowStatus) AndAlso ScrapeOptions.bMainStatus AndAlso
                scrapedshow.StatusSpecified AndAlso Master.eSettings.TVScraperShowStatus AndAlso Not new_Status Then
                DBTV.TVShow.Status = scrapedshow.Status
                APIXML.StatusMapping.RunMapping(DBTV.TVShow.Status)
                new_Status = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowStatus AndAlso Not Master.eSettings.TVLockShowStatus Then
                DBTV.TVShow.Status = String.Empty
            End If

            'Studios
            If (Not DBTV.TVShow.StudiosSpecified OrElse Not Master.eSettings.TVLockShowStudio) AndAlso ScrapeOptions.bMainStudios AndAlso
                scrapedshow.StudiosSpecified AndAlso Master.eSettings.TVScraperShowStudio AndAlso Not new_Studio Then

                Dim _studios As New List(Of String)
                _studios.AddRange(scrapedshow.Studios)
                APIXML.StudioMapping.RunMapping(_studios)

                FilterCountLimit(Master.eSettings.TVScraperShowStudioLimit, _studios)
                DBTV.TVShow.Studios = _studios
                new_Studio = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowStudio AndAlso Not Master.eSettings.TVLockShowStudio Then
                DBTV.TVShow.Studios.Clear()
            End If

            'Tagline
            If (Not DBTV.TVShow.TaglineSpecified OrElse Not Master.eSettings.TVLockShowTagline) AndAlso ScrapeOptions.bMainTagline AndAlso
                scrapedshow.TaglineSpecified AndAlso Master.eSettings.TVScraperShowTagline AndAlso Not new_Tagline Then
                DBTV.TVShow.Tagline = scrapedshow.Tagline
                new_Tagline = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScrapershowTagline AndAlso Not Master.eSettings.TVLockshowTagline Then
                DBTV.TVShow.Tagline = String.Empty
            End If

            'Title
            If (Not DBTV.TVShow.TitleSpecified OrElse Not Master.eSettings.TVLockShowTitle) AndAlso ScrapeOptions.bMainTitle AndAlso
                scrapedshow.TitleSpecified AndAlso Master.eSettings.TVScraperShowTitle AndAlso Not new_Title Then
                DBTV.TVShow.Title = scrapedshow.Title
                new_Title = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowTitle AndAlso Not Master.eSettings.TVLockShowTitle Then
                DBTV.TVShow.Title = String.Empty
            End If

            'User Rating
            If (Not DBTV.TVShow.UserRatingSpecified OrElse Not Master.eSettings.TVLockShowUserRating) AndAlso ScrapeOptions.bMainUserRating AndAlso
                scrapedshow.UserRatingSpecified AndAlso Master.eSettings.TVScraperShowUserRating AndAlso Not new_UserRating Then
                DBTV.TVShow.UserRating = scrapedshow.UserRating
                new_UserRating = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperShowUserRating AndAlso Not Master.eSettings.TVLockShowUserRating Then
                DBTV.TVShow.UserRating = 0
            End If

            'Create KnowSeasons index
            For Each kSeason As MediaContainers.SeasonDetails In scrapedshow.KnownSeasons
                If Not KnownSeasonsIndex.Contains(kSeason.Season) Then
                    KnownSeasonsIndex.Add(kSeason.Season)
                End If
            Next

        Next

        'Certification for MPAA
        If DBTV.TVShow.CertificationsSpecified AndAlso Master.eSettings.TVScraperShowCertForMPAA AndAlso
            (Not Master.eSettings.MovieScraperCertForMPAAFallback AndAlso (Not DBTV.TVShow.MPAASpecified OrElse Not Master.eSettings.TVLockShowMPAA) OrElse
             Not new_MPAA AndAlso (Not DBTV.TVShow.MPAASpecified OrElse Not Master.eSettings.TVLockShowMPAA)) Then

            Dim tmpstring As String = String.Empty
            tmpstring = If(Master.eSettings.TVScraperShowCertCountry = "us", StringUtils.USACertToMPAA(String.Join(" / ", DBTV.TVShow.Certifications.ToArray)), If(Master.eSettings.TVScraperShowCertOnlyValue, String.Join(" / ", DBTV.TVShow.Certifications.ToArray).Split(Convert.ToChar(":"))(1), String.Join(" / ", DBTV.TVShow.Certifications.ToArray)))
            'only update DBMovie if scraped result is not empty/nothing!
            If Not String.IsNullOrEmpty(tmpstring) Then
                DBTV.TVShow.MPAA = tmpstring
            End If
        End If

        'MPAA value if MPAA is not available
        If Not DBTV.TVShow.MPAASpecified AndAlso Not String.IsNullOrEmpty(Master.eSettings.TVScraperShowMPAANotRated) Then
            DBTV.TVShow.MPAA = Master.eSettings.TVScraperShowMPAANotRated
        End If

        'OriginalTitle as Title
        If (Not DBTV.TVShow.TitleSpecified OrElse Not Master.eSettings.TVLockShowTitle) AndAlso Master.eSettings.TVScraperShowOriginalTitleAsTitle AndAlso DBTV.TVShow.OriginalTitleSpecified Then
            DBTV.TVShow.Title = DBTV.TVShow.OriginalTitle
        End If

        'sort Ratings by Default and Type (name)
        If Not preserveRatings Then DBTV.TVShow.Ratings.Items.Sort()

        'sort UniqueIds by Default and Type (name)
        DBTV.TVShow.UniqueIDs.Items.Sort()

        'fallback for title if title is empty
        If Not DBTV.TVShow.TitleSpecified Then
            DBTV.TVShow.Title = StringUtils.FilterTitleFromPath_TVShow(DBTV.ShowPath)
        End If


        'Seasons
        For Each aKnownSeason As Integer In KnownSeasonsIndex
            'create a list of specified episode informations from all scrapers
            Dim ScrapedSeasonList As New List(Of MediaContainers.SeasonDetails)
            For Each nShow As MediaContainers.TVShow In ScrapedList
                For Each nSeasonDetails As MediaContainers.SeasonDetails In nShow.KnownSeasons.Where(Function(f) f.Season = aKnownSeason)
                    ScrapedSeasonList.Add(nSeasonDetails)
                Next
            Next
            'check if we have already saved season information for this scraped season
            Dim lSeasonList = DBTV.Seasons.Where(Function(f) f.TVSeason.Season = aKnownSeason)

            If lSeasonList IsNot Nothing AndAlso lSeasonList.Count > 0 Then
                For Each nSeason As Database.DBElement In lSeasonList
                    MergeDataScraperResults_TVSeason(nSeason, ScrapedSeasonList, ScrapeOptions)
                Next
            Else
                'no existing season found -> add it as "missing" season
                Dim mSeason As New Database.DBElement(Enums.ContentType.TVSeason) With {.TVSeason = New MediaContainers.SeasonDetails With {.Season = aKnownSeason}}
                mSeason = Master.DB.Load_TVShowInfoIntoDBElement(mSeason, DBTV)
                DBTV.Seasons.Add(MergeDataScraperResults_TVSeason(mSeason, ScrapedSeasonList, ScrapeOptions))
            End If
        Next
        'add all season informations to TVShow (for saving season informations to tv show NFO)
        DBTV.TVShow.Seasons.Seasons.Clear()
        For Each kSeason As Database.DBElement In DBTV.Seasons.OrderBy(Function(f) f.TVSeason.Season)
            DBTV.TVShow.Seasons.Seasons.Add(kSeason.TVSeason)
        Next

        'Episodes
        If withEpisodes Then
            'update the tvshow information for each local episode
            For Each lEpisode In DBTV.Episodes
                lEpisode = Master.DB.Load_TVShowInfoIntoDBElement(lEpisode, DBTV)
            Next

            Dim orderedGroups = ScrapedList.SelectMany(Function(show) show.KnownEpisodes).
                GroupBy(Function(episode) (Season:=episode.Season, Episode:=episode.Episode)).
                OrderBy(Function(group) group.Key.Season).ThenBy(Function(group) group.Key.Episode).ToList()
            Dim dates = orderedGroups.SelectMany(Function(group) group.Select(Function(episode) EpisodeAirDate(episode.Aired)).
                Where(Function(aired) aired.Length > 0).Distinct().Select(Function(aired) (Day:=aired, Key:=group.Key))).
                ToLookup(Function(entry) entry.Day, Function(entry) entry.Key)
            Dim localDates = DBTV.Episodes.Where(Function(item) item.FilenameSpecified AndAlso
                (item.TVEpisode.Episode = -1 OrElse DBTV.Ordering = Enums.EpisodeOrdering.DayOfYear)).
                ToLookup(Function(item) EpisodeAirDate(item.TVEpisode.Aired))
            Dim coordinates = orderedGroups.Select(Function(group) LibraryEpisodeCoordinate(group, DBTV.Ordering)).ToList()
            Dim coordinateCounts = coordinates.Where(Function(coordinate) coordinate.HasValue).
                ToLookup(Function(coordinate) coordinate.Value)

            For index = 0 To orderedGroups.Count - 1
                Dim group = orderedGroups(index)
                Dim candidates = group.ToList()
                Dim coordinate = coordinates(index)
                Dim days = candidates.Select(Function(episode) EpisodeAirDate(episode.Aired)).
                    Where(Function(aired) aired.Length > 0).Distinct().Take(2).ToList()
                Dim day = If(days.Count = 1, days.FirstOrDefault(), String.Empty)
                If DBTV.Ordering = Enums.EpisodeOrdering.DayOfYear Then
                    If day.Length > 0 AndAlso dates(day).Count() = 1 AndAlso localDates(day).Count() = 1 Then
                        MergeTVEpisodeForIdentity(localDates(day).Single(), candidates, ScrapeOptions, "air-date", episodeEvaluation)
                    ElseIf days.Count > 0 Then
                        LogEpisodeIdentity(DBTV, candidates, "ambiguous-or-unmatched-date")
                    End If
                    Continue For
                End If

                If Not coordinate.HasValue OrElse coordinateCounts(coordinate.Value).Count() <> 1 Then
                    LogEpisodeIdentity(DBTV, candidates, "unsupported-or-ambiguous-coordinate")
                    Continue For
                End If
                Dim season = coordinate.Value.Season
                Dim number = coordinate.Value.Episode
                Dim localEpisodes = DBTV.Episodes.Where(Function(item) item.FilenameSpecified AndAlso
                    item.TVEpisode.Season = season AndAlso item.TVEpisode.Episode = number).ToList()

                If localEpisodes.Count > 0 Then
                    For Each item In localEpisodes
                        MergeTVEpisodeForIdentity(item, candidates, ScrapeOptions, "number", episodeEvaluation)
                    Next
                    Continue For
                End If

                'Only a date unique in both catalogs can identify an unnumbered local file.
                If day.Length > 0 AndAlso localDates(day).Any() Then
                    If dates(day).Count() = 1 AndAlso localDates(day).Count() = 1 Then
                        Dim item = localDates(day).Single()
                        If MergeTVEpisodeForIdentity(item, candidates, ScrapeOptions, "air-date", episodeEvaluation) Then
                            item.TVEpisode.Episode = number
                            item.TVEpisode.Season = season
                        End If
                    Else
                        LogEpisodeIdentity(DBTV, candidates, "ambiguous-date")
                    End If
                    Continue For
                End If

                Dim existingMissing = DBTV.Episodes.Where(Function(item) item.IDSpecified AndAlso Not item.FilenameIDSpecified AndAlso
                    Not item.FilenameSpecified AndAlso item.TVEpisode.Season = season AndAlso item.TVEpisode.Episode = number).Take(2).ToList()
                If existingMissing.Count > 1 Then
                    logger.Trace("[TV Child Identity] episode ordering={0} result=ambiguous-missing-row", DBTV.Ordering)
                    Continue For
                End If
                Dim missing = If(existingMissing.Count = 1, existingMissing(0),
                    New Database.DBElement(Enums.ContentType.TVEpisode) With {.TVEpisode = New MediaContainers.EpisodeDetails With {.Season = season, .Episode = number}})
                missing = Master.DB.Load_TVShowInfoIntoDBElement(missing, DBTV)
                MergeTVEpisodeForIdentity(missing, candidates, ScrapeOptions, "missing-row")
                If existingMissing.Count = 0 AndAlso missing.TVEpisode.TitleSpecified Then DBTV.Episodes.Add(missing)
            Next
        End If

        'create the "* All Seasons" entry if needed
        Dim tmpAllSeasons As Database.DBElement = DBTV.Seasons.FirstOrDefault(Function(f) f.TVSeason.IsAllSeasons)
        If tmpAllSeasons Is Nothing OrElse tmpAllSeasons.TVSeason Is Nothing Then
            tmpAllSeasons = New Database.DBElement(Enums.ContentType.TVSeason)
            tmpAllSeasons.TVSeason = New MediaContainers.SeasonDetails With {.Season = -1}
            tmpAllSeasons = Master.DB.Load_TVShowInfoIntoDBElement(tmpAllSeasons, DBTV)
            DBTV.Seasons.Add(tmpAllSeasons)
        End If

        'cleanup seasons they don't have any episode
        Dim iIndex As Integer = 0
        While iIndex <= DBTV.Seasons.Count - 1
            Dim iSeason As Integer = DBTV.Seasons.Item(iIndex).TVSeason.Season
            If Not iSeason = -1 AndAlso DBTV.Episodes.Where(Function(f) f.TVEpisode.Season = iSeason).Count = 0 Then
                DBTV.Seasons.RemoveAt(iIndex)
            Else
                iIndex += 1
            End If
        End While

        episodeEvaluation?.Complete(DBTV.TVShow)
        Return DBTV
    End Function

    Public Shared Function MergeDataScraperResults_TVSeason(ByRef DBTVSeason As Database.DBElement, ByVal ScrapedList As List(Of MediaContainers.SeasonDetails), ByVal ScrapeOptions As Structures.ScrapeOptions) As Database.DBElement

        'protects the first scraped result against overwriting
        Dim new_Aired As Boolean = False
        Dim new_Plot As Boolean = False
        Dim new_Season As Boolean = False
        Dim new_Title As Boolean = False

        For Each scrapedseason In ScrapedList

            'UniqueIDs
            If scrapedseason.UniqueIDsSpecified Then
                DBTVSeason.TVSeason.UniqueIDs.AddRange(scrapedseason.UniqueIDs)
            End If

            'Season number
            If scrapedseason.SeasonSpecified AndAlso Not new_Season Then
                DBTVSeason.TVSeason.Season = scrapedseason.Season
                new_Season = True
            End If

            'Aired
            If (Not DBTVSeason.TVSeason.AiredSpecified OrElse Not Master.eSettings.TVLockEpisodeAired) AndAlso ScrapeOptions.bSeasonAired AndAlso
                scrapedseason.AiredSpecified AndAlso Master.eSettings.TVScraperSeasonAired AndAlso Not new_Aired Then
                DBTVSeason.TVSeason.Aired = scrapedseason.Aired
                new_Aired = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperSeasonAired AndAlso Not Master.eSettings.TVLockEpisodeAired Then
                DBTVSeason.TVSeason.Aired = String.Empty
            End If

            'Plot
            If (Not DBTVSeason.TVSeason.PlotSpecified OrElse Not Master.eSettings.TVLockSeasonPlot) AndAlso ScrapeOptions.bSeasonPlot AndAlso
                scrapedseason.PlotSpecified AndAlso Master.eSettings.TVScraperSeasonPlot AndAlso Not new_Plot Then
                DBTVSeason.TVSeason.Plot = scrapedseason.Plot
                new_Plot = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperSeasonPlot AndAlso Not Master.eSettings.TVLockSeasonPlot Then
                DBTVSeason.TVSeason.Plot = String.Empty
            End If

            'Title
            If (Not DBTVSeason.TVSeason.TitleSpecified OrElse Not Master.eSettings.TVLockSeasonTitle) AndAlso ScrapeOptions.bSeasonTitle AndAlso
                scrapedseason.TitleSpecified AndAlso Not String.IsNullOrEmpty(StringUtils.FilterSeasonTitle(scrapedseason.Title)) AndAlso Master.eSettings.TVScraperSeasonTitle AndAlso Not new_Title Then
                DBTVSeason.TVSeason.Title = scrapedseason.Title
                new_Title = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperSeasonTitle AndAlso Not Master.eSettings.TVLockSeasonTitle Then
                DBTVSeason.TVSeason.Title = String.Empty
            End If
        Next

        'sort UniqueIds by Default and Type (name)
        DBTVSeason.TVSeason.UniqueIDs.Items.Sort()

        Return DBTVSeason
    End Function
    ''' <summary>
    ''' Returns the "merged" result of each data scraper results
    ''' </summary>
    ''' <param name="DBTVEpisode">Episode to be scraped</param>
    ''' <param name="ScrapedList"><c>List(Of MediaContainers.EpisodeDetails)</c> which contains unfiltered results of each data scraper</param>
    ''' <returns>The scrape result of episode (after applying various global scraper settings here)</returns>
    ''' <remarks>
    ''' This is used to determine the result of data scraping by going through all scraperesults of every data scraper and applying global data scraper settings here!
    ''' 
    ''' 2014/09/01 Cocotus - First implementation: Moved all global lock settings in various data scrapers to this function, only apply them once and not in every data scraper module! Should be more maintainable!
    ''' </remarks>
    Private Shared Function MergeDataScraperResults_TVEpisode(ByRef DBTVEpisode As Database.DBElement, ByVal ScrapedList As List(Of MediaContainers.EpisodeDetails), ByVal ScrapeOptions As Structures.ScrapeOptions) As Database.DBElement

        Dim preserveRatings = Master.eSettings.TVLockEpisodeRating AndAlso DBTVEpisode.TVEpisode.RatingsSpecified

        'protects the first scraped result against overwriting
        Dim new_Actors As Boolean = False
        Dim new_Aired As Boolean = False
        Dim new_Countries As Boolean = False
        Dim new_Credits As Boolean = False
        Dim new_Directors As Boolean = False
        Dim new_Episode As Boolean = False
        Dim new_GuestStars As Boolean = False
        Dim new_OriginalTitle As Boolean = False
        Dim new_Plot As Boolean = False
        Dim new_Rating As Boolean = False
        Dim new_Runtime As Boolean = False
        Dim new_Season As Boolean = False
        Dim new_ThumbPoster As Boolean = False
        Dim new_Title As Boolean = False
        Dim new_UserRating As Boolean = False

        ''If "Use Preview Datascraperresults" option is enabled, a preview window which displays all datascraperresults will be opened before showing the Edit Movie page!
        'If (ScrapeType = Enums.ScrapeType_Movie_MovieSet_TV.SingleScrape OrElse ScrapeType = Enums.ScrapeType_Movie_MovieSet_TV.SingleField) AndAlso Master.eSettings.MovieScraperUseDetailView AndAlso ScrapedList.Count > 0 Then
        '    PreviewDataScraperResults(ScrapedList)
        'End If

        For Each scrapedepisode In ScrapedList

            'UniqueIDs
            If scrapedepisode.UniqueIDsSpecified Then
                DBTVEpisode.TVEpisode.UniqueIDs.AddRange(scrapedepisode.UniqueIDs)
            End If

            'DisplayEpisode
            If scrapedepisode.DisplayEpisodeSpecified Then
                DBTVEpisode.TVEpisode.DisplayEpisode = scrapedepisode.DisplayEpisode
            End If

            'DisplaySeason
            If scrapedepisode.DisplaySeasonSpecified Then
                DBTVEpisode.TVEpisode.DisplaySeason = scrapedepisode.DisplaySeason
            End If

            'Actors
            If (Not DBTVEpisode.TVEpisode.ActorsSpecified OrElse Not Master.eSettings.TVLockEpisodeActors) AndAlso ScrapeOptions.bEpisodeActors AndAlso
                scrapedepisode.ActorsSpecified AndAlso Master.eSettings.TVScraperEpisodeActors AndAlso Not new_Actors Then

                If Master.eSettings.TVScraperCastWithImgOnly Then
                    FilterOnlyPersonsWithImage(scrapedepisode.Actors)
                End If
                FilterCountLimit(Master.eSettings.TVScraperEpisodeActorsLimit, scrapedepisode.Actors)
                'added check if there's any actors left to add, if not then try with results of following scraper...
                If scrapedepisode.ActorsSpecified Then
                    ReorderPersons(scrapedepisode.Actors)
                    DBTVEpisode.TVEpisode.Actors = scrapedepisode.Actors
                    new_Actors = True
                End If

            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperEpisodeActors AndAlso Not Master.eSettings.TVLockEpisodeActors Then
                DBTVEpisode.TVEpisode.Actors.Clear()
            End If

            'Aired
            If (Not DBTVEpisode.TVEpisode.AiredSpecified OrElse Not Master.eSettings.TVLockEpisodeAired) AndAlso ScrapeOptions.bEpisodeAired AndAlso
                scrapedepisode.AiredSpecified AndAlso Master.eSettings.TVScraperEpisodeAired AndAlso Not new_Aired Then
                DBTVEpisode.TVEpisode.Aired = NumUtils.DateToISO8601Date(scrapedepisode.Aired)
                new_Aired = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperEpisodeAired AndAlso Not Master.eSettings.TVLockEpisodeAired Then
                DBTVEpisode.TVEpisode.Aired = String.Empty
            End If

            'Credits
            If (Not DBTVEpisode.TVEpisode.CreditsSpecified OrElse Not Master.eSettings.TVLockEpisodeCredits) AndAlso
                scrapedepisode.CreditsSpecified AndAlso Master.eSettings.TVScraperEpisodeCredits AndAlso Not new_Credits Then
                DBTVEpisode.TVEpisode.Credits = scrapedepisode.Credits
                new_Credits = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperEpisodeCredits AndAlso Not Master.eSettings.TVLockEpisodeCredits Then
                DBTVEpisode.TVEpisode.Credits.Clear()
            End If

            'Directors
            If (Not DBTVEpisode.TVEpisode.DirectorsSpecified OrElse Not Master.eSettings.TVLockEpisodeDirector) AndAlso ScrapeOptions.bEpisodeDirectors AndAlso
                scrapedepisode.DirectorsSpecified AndAlso Master.eSettings.TVScraperEpisodeDirector AndAlso Not new_Directors Then
                DBTVEpisode.TVEpisode.Directors = scrapedepisode.Directors
                new_Directors = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperEpisodeDirector AndAlso Not Master.eSettings.TVLockEpisodeDirector Then
                DBTVEpisode.TVEpisode.Directors.Clear()
            End If

            'GuestStars
            If (Not DBTVEpisode.TVEpisode.GuestStarsSpecified OrElse Not Master.eSettings.TVLockEpisodeGuestStars) AndAlso ScrapeOptions.bEpisodeGuestStars AndAlso
                scrapedepisode.GuestStarsSpecified AndAlso Master.eSettings.TVScraperEpisodeGuestStars AndAlso Not new_GuestStars Then

                If Master.eSettings.TVScraperCastWithImgOnly Then
                    FilterOnlyPersonsWithImage(scrapedepisode.GuestStars)
                End If
                FilterCountLimit(Master.eSettings.TVScraperEpisodeGuestStarsLimit, scrapedepisode.GuestStars)
                'added check if there's any actors left to add, if not then try with results of following scraper...
                If scrapedepisode.GuestStarsSpecified Then
                    ReorderPersons(scrapedepisode.GuestStars)
                    DBTVEpisode.TVEpisode.GuestStars = scrapedepisode.GuestStars
                    new_GuestStars = True
                End If
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperEpisodeGuestStars AndAlso Not Master.eSettings.TVLockEpisodeGuestStars Then
                DBTVEpisode.TVEpisode.GuestStars.Clear()
            End If

            'Plot
            If (Not DBTVEpisode.TVEpisode.PlotSpecified OrElse Not Master.eSettings.TVLockEpisodePlot) AndAlso ScrapeOptions.bEpisodePlot AndAlso
                scrapedepisode.PlotSpecified AndAlso Master.eSettings.TVScraperEpisodePlot AndAlso Not new_Plot Then
                DBTVEpisode.TVEpisode.Plot = scrapedepisode.Plot
                new_Plot = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperEpisodePlot AndAlso Not Master.eSettings.TVLockEpisodePlot Then
                DBTVEpisode.TVEpisode.Plot = String.Empty
            End If

            'Ratings
            If Not preserveRatings AndAlso ScrapeOptions.bEpisodeRating AndAlso scrapedepisode.RatingsSpecified AndAlso Master.eSettings.TVScraperEpisodeRating Then
                'remove old entries that cannot be assigned to a source
                DBTVEpisode.TVEpisode.Ratings.Items.RemoveAll(Function(f) f.Type = "default")
                'add new ratings
                DBTVEpisode.TVEpisode.Ratings.AddRange(scrapedepisode.Ratings)
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperEpisodeRating AndAlso Not Master.eSettings.TVLockEpisodeRating Then
                DBTVEpisode.TVEpisode.Ratings.Items.Clear()
            End If

            'User Rating
            If (Not DBTVEpisode.TVEpisode.UserRatingSpecified OrElse Not Master.eSettings.TVLockEpisodeUserRating) AndAlso ScrapeOptions.bEpisodeUserRating AndAlso
                scrapedepisode.UserRatingSpecified AndAlso Master.eSettings.TVScraperEpisodeUserRating AndAlso Not new_UserRating Then
                DBTVEpisode.TVEpisode.UserRating = scrapedepisode.UserRating
                new_UserRating = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperEpisodeUserRating AndAlso Not Master.eSettings.TVLockEpisodeUserRating Then
                DBTVEpisode.TVEpisode.UserRating = 0
            End If

            'Runtime
            If (Not DBTVEpisode.TVEpisode.RuntimeSpecified OrElse Not Master.eSettings.TVLockEpisodeRuntime) AndAlso ScrapeOptions.bEpisodeRuntime AndAlso
                scrapedepisode.RuntimeSpecified AndAlso Master.eSettings.TVScraperEpisodeRuntime AndAlso Not new_Runtime Then
                DBTVEpisode.TVEpisode.Runtime = scrapedepisode.Runtime
                new_Runtime = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperEpisodeRuntime AndAlso Not Master.eSettings.TVLockEpisodeRuntime Then
                DBTVEpisode.TVEpisode.Runtime = String.Empty
            End If

            'ThumbPoster
            If (Not String.IsNullOrEmpty(scrapedepisode.ThumbPoster.URLOriginal) OrElse Not String.IsNullOrEmpty(scrapedepisode.ThumbPoster.URLThumb)) AndAlso Not new_ThumbPoster Then
                DBTVEpisode.TVEpisode.ThumbPoster = scrapedepisode.ThumbPoster
                new_ThumbPoster = True
            End If

            'Title
            If (Not DBTVEpisode.TVEpisode.TitleSpecified OrElse Not Master.eSettings.TVLockEpisodeTitle) AndAlso ScrapeOptions.bEpisodeTitle AndAlso
               scrapedepisode.TitleSpecified AndAlso Master.eSettings.TVScraperEpisodeTitle AndAlso Not new_Title Then
                DBTVEpisode.TVEpisode.Title = scrapedepisode.Title
                new_Title = True
            ElseIf Master.eSettings.TVScraperCleanFields AndAlso Not Master.eSettings.TVScraperEpisodeTitle AndAlso Not Master.eSettings.TVLockEpisodeTitle Then
                DBTVEpisode.TVEpisode.Title = String.Empty
            End If
        Next

        'Add GuestStars to Actors
        If DBTVEpisode.TVEpisode.GuestStarsSpecified AndAlso Master.eSettings.TVScraperEpisodeGuestStarsToActors AndAlso Not Master.eSettings.TVLockEpisodeActors Then
            DBTVEpisode.TVEpisode.Actors.AddRange(DBTVEpisode.TVEpisode.GuestStars)

            'run the limit filter again
            FilterCountLimit(Master.eSettings.TVScraperEpisodeActorsLimit, DBTVEpisode.TVEpisode.Actors)

            'reorder again
            ReorderPersons(DBTVEpisode.TVEpisode.Actors)
        End If

        'sort Ratings by Default and Type (name)
        If Not preserveRatings Then DBTVEpisode.TVEpisode.Ratings.Items.Sort()

        'sort UniqueIds by Default and Type (name)
        DBTVEpisode.TVEpisode.UniqueIDs.Items.Sort()

        'TV Show Runtime for Episode Runtime
        If Not DBTVEpisode.TVEpisode.RuntimeSpecified AndAlso Master.eSettings.TVScraperUseSRuntimeForEp AndAlso DBTVEpisode.TVShow.RuntimeSpecified Then
            DBTVEpisode.TVEpisode.Runtime = DBTVEpisode.TVShow.Runtime
        End If

        Return DBTVEpisode
    End Function

    Public Shared Function MergeDataScraperResults_TVEpisode_Single(ByRef DBTVEpisode As Database.DBElement, ByVal ScrapedList As List(Of MediaContainers.EpisodeDetails), ByVal ScrapeOptions As Structures.ScrapeOptions) As Database.DBElement
        MergeTVEpisodeSingle(DBTVEpisode, ScrapedList, ScrapeOptions)
        Return DBTVEpisode
    End Function

    Friend Shared Function MergeTVEpisodeSingle(item As Database.DBElement, candidates As List(Of MediaContainers.EpisodeDetails),
                                                options As Structures.ScrapeOptions) As Boolean
        Dim local = item.TVEpisode
        Dim eligible = candidates.Where(Function(candidate) TVChildIdEvidence(local.UniqueIDs, candidate.UniqueIDs) <> "id-conflict").ToList()
        Dim groups = eligible.GroupBy(Function(candidate) (candidate.Season, candidate.Episode)).ToList()
        If groups.Count <> 1 Then
            LogEpisodeIdentity(item, candidates, "ambiguous-or-no-candidate")
            Return False
        End If

        Dim coordinate = LibraryEpisodeCoordinate(groups(0), item.Ordering)
        Dim idMatch = eligible.Any(Function(candidate) TVChildIdEvidence(local.UniqueIDs, candidate.UniqueIDs) = "id-match")
        Dim day = EpisodeAirDate(local.Aired)
        Dim hasAlternate = eligible.Any(Function(candidate) (item.Ordering = Enums.EpisodeOrdering.DVD AndAlso
            candidate.SeasonDVD >= 0 AndAlso candidate.EpisodeDVD >= 0) OrElse
            (item.Ordering = Enums.EpisodeOrdering.Absolute AndAlso candidate.EpisodeAbsolute >= 0))
        Dim dateLookup = item.Ordering = Enums.EpisodeOrdering.DayOfYear OrElse (day.Length > 0 AndAlso
            (local.Episode < 0 OrElse (Not hasAlternate AndAlso Not coordinate.HasValue AndAlso
                eligible.Any(Function(candidate) candidate.ConfirmedAirDateLookup))))
        If dateLookup Then
            Dim days = eligible.Select(Function(candidate) EpisodeAirDate(candidate.Aired)).
                Where(Function(aired) aired.Length > 0).Distinct().Take(2).ToList()
            If Not idMatch AndAlso (day.Length = 0 OrElse days.Count <> 1 OrElse days(0) <> day) Then
                LogEpisodeIdentity(item, candidates, "unverified-date")
                Return False
            End If
        ElseIf Not idMatch AndAlso (Not coordinate.HasValue OrElse
            (local.Season >= 0 AndAlso local.Season <> coordinate.Value.Season) OrElse
            (local.Episode >= 0 AndAlso local.Episode <> coordinate.Value.Episode)) Then
            LogEpisodeIdentity(item, candidates, "unsupported-or-conflicting-coordinate")
            Return False
        End If

        If Not MergeTVEpisodeForIdentity(item, eligible, options, If(dateLookup, "air-date", "number")) Then Return False
        If coordinate.HasValue Then
            If local.Season < 0 Then local.Season = coordinate.Value.Season
            If local.Episode < 0 Then local.Episode = coordinate.Value.Episode
        End If
        Return True
    End Function

    Private Shared Function LibraryEpisodeCoordinate(candidates As IEnumerable(Of MediaContainers.EpisodeDetails),
                                                      ordering As Enums.EpisodeOrdering) As (Season As Integer, Episode As Integer)?
        Select Case ordering
            Case Enums.EpisodeOrdering.Standard
                Dim first = candidates.First()
                If first.Season >= 0 AndAlso first.Episode >= 0 Then Return (first.Season, first.Episode)
            Case Enums.EpisodeOrdering.DVD
                Dim pairs = candidates.Where(Function(candidate) candidate.SeasonDVD >= 0 AndAlso candidate.EpisodeDVD >= 0).
                    Select(Function(candidate) (candidate.SeasonDVD, candidate.EpisodeDVD)).Distinct().Take(2).ToList()
                If pairs.Count = 1 Then
                    Dim pair = pairs(0)
                    If pair.EpisodeDVD <= Integer.MaxValue AndAlso Math.Truncate(pair.EpisodeDVD) = pair.EpisodeDVD Then
                        Return (pair.SeasonDVD, CInt(pair.EpisodeDVD))
                    End If
                End If
            Case Enums.EpisodeOrdering.Absolute
                Dim numbers = candidates.Select(Function(candidate) candidate.EpisodeAbsolute).
                    Where(Function(number) number >= 0).Distinct().Take(2).ToList()
                If numbers.Count = 1 Then Return (1, numbers(0))
        End Select
        Return Nothing
    End Function

    Private Shared Function EpisodeAirDate(aired As String) As String
        Dim day As Date
        Return If(Date.TryParseExact(aired, "yyyy-MM-dd", Globalization.CultureInfo.InvariantCulture,
                                     Globalization.DateTimeStyles.None, day), day.ToString("yyyy-MM-dd", Globalization.CultureInfo.InvariantCulture), String.Empty)
    End Function

    Private Shared Function MergeTVEpisodeForIdentity(item As Database.DBElement, candidates As List(Of MediaContainers.EpisodeDetails),
                                                       options As Structures.ScrapeOptions, reason As String,
                                                       Optional diagnostics As TVEpisodeMergePreview.WholeShowEvaluation = Nothing) As Boolean
        LogEpisodeIdentity(item, candidates, reason)
        Dim accepted As New List(Of MediaContainers.EpisodeDetails)
        For Each candidate In candidates
            If TVChildIdEvidence(item.TVEpisode.UniqueIDs, candidate.UniqueIDs) = "id-conflict" OrElse
                accepted.Any(Function(previous) TVChildIdEvidence(previous.UniqueIDs, candidate.UniqueIDs) = "id-conflict") Then Continue For
            accepted.Add(candidate)
        Next
        If accepted.Count = 0 Then
            If item.FilenameSpecified Then diagnostics?.Skip("identity-conflict")
            Return False
        End If
        Dim stored = diagnostics?.Capture(item)
        MergeDataScraperResults_TVEpisode(item, accepted, options)
        diagnostics?.Compare(stored, item.TVEpisode, options, candidates, reason = "air-date")
        Return True
    End Function

    Friend Shared Function TVChildIdEvidence(stored As MediaContainers.UniqueidContainer,
                                            returned As MediaContainers.UniqueidContainer) As String
        Dim matched As Boolean = False
        For Each incoming In returned.Items.Where(Function(id) id.TypeSpecified AndAlso id.ValueSpecified AndAlso
            Not String.Equals(id.Type, "unknown", StringComparison.OrdinalIgnoreCase) AndAlso
            Not String.Equals(id.Type, "default", StringComparison.OrdinalIgnoreCase))
            Dim known = stored.Items.FirstOrDefault(Function(id) id.ValueSpecified AndAlso
                String.Equals(id.Type, incoming.Type, StringComparison.OrdinalIgnoreCase))
            If known Is Nothing Then Continue For
            If Not String.Equals(known.Value, incoming.Value, StringComparison.OrdinalIgnoreCase) Then Return "id-conflict"
            matched = True
        Next
        Return If(matched, "id-match", "no-shared-id")
    End Function

    Private Shared Sub LogEpisodeIdentity(item As Database.DBElement, candidates As IEnumerable(Of MediaContainers.EpisodeDetails), reason As String)
        If Not logger.IsTraceEnabled Then Return
        Dim known = item.TVEpisode?.UniqueIDs
        For Each candidate In candidates
            logger.Trace("[TV Child Identity] episode ordering={0} parent-known={1} provider={2} ids={3} aired={4}/{5} dvd={6}/{7} absolute={8} date={9} result={10}",
                item.Ordering, item.TVShow.UniqueIDsSpecified, candidate.Scrapersource,
                If(known Is Nothing, "no-library-episode", TVChildIdEvidence(known, candidate.UniqueIDs)),
                candidate.Season, candidate.Episode, candidate.SeasonDVD, candidate.EpisodeDVD.ToString(Globalization.CultureInfo.InvariantCulture),
                candidate.EpisodeAbsolute, EpisodeAirDate(candidate.Aired), reason)
        Next
    End Sub

    ''' <summary>
    ''' Removes names without any text. Providers and older NFO files contain them (&lt;director /&gt;), and Kodi rejects the whole item because of one.
    ''' </summary>
    Friend Shared Sub RemoveBlankNames(ParamArray lists As List(Of String)())
        For Each names In lists
            names?.RemoveAll(Function(name) String.IsNullOrWhiteSpace(name))
        Next
    End Sub

    Public Shared Function CleanNFO_Movies(ByVal mNFO As MediaContainers.Movie) As MediaContainers.Movie
        If mNFO IsNot Nothing Then
            RemoveBlankNames(mNFO.Credits, mNFO.Directors)
            mNFO.Outline = mNFO.Outline.Replace(vbCrLf, vbLf).Replace(vbLf, vbCrLf)
            mNFO.Plot = mNFO.Plot.Replace(vbCrLf, vbLf).Replace(vbLf, vbCrLf)
            mNFO.Premiered = NumUtils.DateToISO8601Date(mNFO.Premiered)
            mNFO.Votes = NumUtils.CleanVotes(mNFO.Votes)
            If mNFO.FileInfoSpecified Then
                If mNFO.FileInfo.StreamDetails.AudioSpecified Then
                    For Each aStream In mNFO.FileInfo.StreamDetails.Audio.Where(Function(f) f.LanguageSpecified AndAlso Not f.LongLanguageSpecified)
                        aStream.LongLanguage = Localization.Languages.Get_Name_By_Alpha3(aStream.Language)
                    Next
                End If
                If mNFO.FileInfo.StreamDetails.SubtitleSpecified Then
                    For Each sStream In mNFO.FileInfo.StreamDetails.Subtitle.Where(Function(f) f.LanguageSpecified AndAlso Not f.LongLanguageSpecified)
                        sStream.LongLanguage = Localization.Languages.Get_Name_By_Alpha3(sStream.Language)
                    Next
                End If
            End If
            If mNFO.SetsSpecified Then
                For i = mNFO.Sets.Items.Count - 1 To 0 Step -1
                    If Not mNFO.Sets.Items(i).TitleSpecified Then
                        mNFO.Sets.Items.RemoveAt(i)
                    End If
                Next
            End If

            'changes a LongLanguage to Alpha2 code
            If mNFO.LanguageSpecified Then
                Dim Language = APIXML.ScraperLanguages.Languages.FirstOrDefault(Function(l) l.Name = mNFO.Language)
                If Language IsNot Nothing Then
                    mNFO.Language = Language.Abbreviation
                Else
                    'check if it's a valid Alpha2 code or remove the information the use the source default language
                    Dim ShortLanguage = APIXML.ScraperLanguages.Languages.FirstOrDefault(Function(l) l.Abbreviation = mNFO.Language)
                    If ShortLanguage Is Nothing Then
                        mNFO.Language = String.Empty
                    End If
                End If
            End If

            Return mNFO
        Else
            Return mNFO
        End If
    End Function

    Public Shared Function CleanNFO_TVEpisodes(ByVal eNFO As MediaContainers.EpisodeDetails) As MediaContainers.EpisodeDetails
        If eNFO IsNot Nothing Then
            RemoveBlankNames(eNFO.Credits, eNFO.Directors)
            eNFO.Aired = NumUtils.DateToISO8601Date(eNFO.Aired)
            eNFO.Votes = NumUtils.CleanVotes(eNFO.Votes)
            If eNFO.FileInfoSpecified Then
                If eNFO.FileInfo.StreamDetails.AudioSpecified Then
                    For Each aStream In eNFO.FileInfo.StreamDetails.Audio.Where(Function(f) f.LanguageSpecified AndAlso Not f.LongLanguageSpecified)
                        aStream.LongLanguage = Localization.Languages.Get_Name_By_Alpha3(aStream.Language)
                    Next
                End If
                If eNFO.FileInfo.StreamDetails.SubtitleSpecified Then
                    For Each sStream In eNFO.FileInfo.StreamDetails.Subtitle.Where(Function(f) f.LanguageSpecified AndAlso Not f.LongLanguageSpecified)
                        sStream.LongLanguage = Localization.Languages.Get_Name_By_Alpha3(sStream.Language)
                    Next
                End If
            End If
            Return eNFO
        Else
            Return eNFO
        End If
    End Function

    Public Shared Function CleanNFO_TVShow(ByVal mNFO As MediaContainers.TVShow) As MediaContainers.TVShow
        If mNFO IsNot Nothing Then
            RemoveBlankNames(mNFO.Creators, mNFO.Directors)
            mNFO.Plot = mNFO.Plot.Replace(vbCrLf, vbLf).Replace(vbLf, vbCrLf)
            mNFO.Premiered = NumUtils.DateToISO8601Date(mNFO.Premiered)
            mNFO.Votes = NumUtils.CleanVotes(mNFO.Votes)

            'changes a LongLanguage to Alpha2 code
            If mNFO.LanguageSpecified Then
                Dim Language = APIXML.ScraperLanguages.Languages.FirstOrDefault(Function(l) l.Name = mNFO.Language)
                If Language IsNot Nothing Then
                    mNFO.Language = Language.Abbreviation
                Else
                    'check if it's a valid Alpha2 code or remove the information the use the source default language
                    Dim ShortLanguage = APIXML.ScraperLanguages.Languages.FirstOrDefault(Function(l) l.Abbreviation = mNFO.Language)
                    If ShortLanguage Is Nothing Then
                        mNFO.Language = String.Empty
                    End If
                End If
            End If

            'Boxee support
            If Master.eSettings.TVUseBoxee Then
                If mNFO.BoxeeTvDbSpecified AndAlso Not mNFO.UniqueIDs.TVDbIdSpecified Then
                    mNFO.UniqueIDs.TVDbId = mNFO.BoxeeTVDb
                    mNFO.BlankBoxeeId()
                End If
            End If

            Return mNFO
        Else
            Return mNFO
        End If
    End Function
    ''' <summary>
    ''' Delete all movie NFOs
    ''' </summary>
    ''' <param name="DBMovie"></param>
    ''' <remarks></remarks>
    Public Shared Sub DeleteNFO_Movie(ByVal DBMovie As Database.DBElement, ByVal ForceFileCleanup As Boolean)
        If Not DBMovie.FilenameSpecified Then Return

        Try
            For Each a In FileUtils.GetFilenameList.Movie(DBMovie, Enums.ModifierType.MainNFO, ForceFileCleanup)
                If File.Exists(a) Then
                    File.Delete(a)
                End If
            Next
        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name & Convert.ToChar(Windows.Forms.Keys.Tab) & "<" & DBMovie.Filename & ">")
        End Try
    End Sub
    ''' <summary>
    ''' Delete all movie NFOs
    ''' </summary>
    ''' <param name="DBMovieSet"></param>
    ''' <remarks></remarks>
    Public Shared Sub DeleteNFO_MovieSet(ByVal DBMovieSet As Database.DBElement, ByVal ForceFileCleanup As Boolean, Optional bForceOldTitle As Boolean = False)
        If Not DBMovieSet.MovieSet.TitleSpecified Then Return

        NfoExtras.DeleteSetNfo(If(bForceOldTitle, DBMovieSet.MovieSet.OldTitle, DBMovieSet.MovieSet.Title))

        Try
            For Each a In FileUtils.GetFilenameList.MovieSet(DBMovieSet, Enums.ModifierType.MainNFO, bForceOldTitle)
                If File.Exists(a) Then
                    File.Delete(a)
                End If
            Next
        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name & Convert.ToChar(Windows.Forms.Keys.Tab) & "<" & DBMovieSet.Filename & ">")
        End Try
    End Sub

    Private Shared Sub FilterOnlyPersonsWithImage(ByRef lstPerson As List(Of MediaContainers.Person))
        If lstPerson IsNot Nothing Then
            lstPerson = lstPerson.Where(Function(f) f.URLOriginalSpecified).ToList
        End If
    End Sub

    Private Shared Sub FilterCountLimit(ByVal iLimit As Integer, ByRef lstPerson As List(Of MediaContainers.Person))
        If Not iLimit = 0 AndAlso iLimit < lstPerson.Count Then
            lstPerson.RemoveRange(iLimit, lstPerson.Count - iLimit)
        End If
    End Sub

    Private Shared Sub FilterCountLimit(ByVal iLimit As Integer, ByRef lstString As List(Of String))
        If Not iLimit = 0 AndAlso iLimit < lstString.Count Then
            lstString.RemoveRange(iLimit, lstString.Count - iLimit)
        End If
    End Sub

    Public Shared Function FIToString(ByVal miFI As MediaContainers.Fileinfo, ByVal isTV As Boolean) As String
        '//
        ' Convert Fileinfo into a string to be displayed in the GUI
        '\\

        Dim strOutput As New StringBuilder
        Dim iVS As Integer = 1
        Dim iAS As Integer = 1
        Dim iSS As Integer = 1

        Try
            If miFI IsNot Nothing Then

                If miFI.StreamDetails IsNot Nothing Then
                    If miFI.StreamDetails.VideoSpecified Then strOutput.AppendFormat("{0}: {1}{2}", Master.eLang.GetString(595, "Video Streams"), miFI.StreamDetails.Video.Count.ToString, Environment.NewLine)
                    If miFI.StreamDetails.AudioSpecified Then strOutput.AppendFormat("{0}: {1}{2}", Master.eLang.GetString(596, "Audio Streams"), miFI.StreamDetails.Audio.Count.ToString, Environment.NewLine)
                    If miFI.StreamDetails.SubtitleSpecified Then strOutput.AppendFormat("{0}: {1}{2}", Master.eLang.GetString(597, "Subtitle  Streams"), miFI.StreamDetails.Subtitle.Count.ToString, Environment.NewLine)
                    For Each miVideo As MediaContainers.Video In miFI.StreamDetails.Video
                        strOutput.AppendFormat("{0}{1} {2}{0}", Environment.NewLine, Master.eLang.GetString(617, "Video Stream"), iVS)
                        If miVideo.WidthSpecified AndAlso miVideo.HeightSpecified Then strOutput.AppendFormat("- {0}{1}", String.Format(Master.eLang.GetString(269, "Size: {0}x{1}"), miVideo.Width, miVideo.Height), Environment.NewLine)
                        If miVideo.AspectSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", Master.eLang.GetString(614, "Aspect Ratio"), miVideo.Aspect, Environment.NewLine)
                        If miVideo.ScantypeSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", Master.eLang.GetString(605, "Scan Type"), miVideo.Scantype, Environment.NewLine)
                        If miVideo.HdrTypeSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", "HDR", MediaInfo.GetHdrName(miVideo.HdrType), Environment.NewLine)
                        If miVideo.CodecSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", Master.eLang.GetString(604, "Codec"), miVideo.Codec, Environment.NewLine)
                        If miVideo.BitrateSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", "Bitrate", miVideo.Bitrate, Environment.NewLine)
                        If miVideo.DurationSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", Master.eLang.GetString(609, "Duration"), miVideo.Duration, Environment.NewLine)
                        'for now return filesize in mbytes instead of bytes(default)
                        If miVideo.Filesize > 0 Then strOutput.AppendFormat("- {0}: {1}{2}", Master.eLang.GetString(1455, "Filesize [MB]"), CStr(NumUtils.ConvertBytesTo(CLng(miVideo.Filesize), NumUtils.FileSizeUnit.Megabyte, 0)), Environment.NewLine)
                        If miVideo.LongLanguageSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", Master.eLang.GetString(610, "Language"), miVideo.LongLanguage, Environment.NewLine)
                        If miVideo.MultiViewCountSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", Master.eLang.GetString(1156, "MultiView Count"), miVideo.MultiViewCount, Environment.NewLine)
                        If miVideo.MultiViewLayoutSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", Master.eLang.GetString(1157, "MultiView Layout"), miVideo.MultiViewLayout, Environment.NewLine)
                        If miVideo.StereoModeSpecified Then strOutput.AppendFormat("- {0}: {1} ({2})", Master.eLang.GetString(1286, "StereoMode"), miVideo.StereoMode, miVideo.ShortStereoMode)
                        iVS += 1
                    Next

                    strOutput.Append(Environment.NewLine)

                    For Each miAudio As MediaContainers.Audio In miFI.StreamDetails.Audio
                        'audio
                        strOutput.AppendFormat("{0}{1} {2}{0}", Environment.NewLine, Master.eLang.GetString(618, "Audio Stream"), iAS.ToString)
                        If miAudio.CodecSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", Master.eLang.GetString(604, "Codec"), miAudio.Codec, Environment.NewLine)
                        If miAudio.ChannelsSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", Master.eLang.GetString(611, "Channels"), miAudio.Channels, Environment.NewLine)
                        If miAudio.BitrateSpecified Then strOutput.AppendFormat("- {0}: {1}{2}", "Bitrate", miAudio.Bitrate, Environment.NewLine)
                        If miAudio.LongLanguageSpecified Then strOutput.AppendFormat("- {0}: {1}", Master.eLang.GetString(610, "Language"), miAudio.LongLanguage)
                        iAS += 1
                    Next

                    strOutput.Append(Environment.NewLine)

                    For Each miSub As MediaContainers.Subtitle In miFI.StreamDetails.Subtitle
                        'subtitles
                        strOutput.AppendFormat("{0}{1} {2}{0}", Environment.NewLine, Master.eLang.GetString(619, "Subtitle Stream"), iSS.ToString)
                        If miSub.LongLanguageSpecified Then strOutput.AppendFormat("- {0}: {1}", Master.eLang.GetString(610, "Language"), miSub.LongLanguage)
                        iSS += 1
                    Next
                End If
            End If
        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try

        If strOutput.ToString.Trim.Length > 0 Then
            Return strOutput.ToString
        Else
            If isTV Then
                Return Master.eLang.GetString(504, "Meta Data is not available for this episode. Try rescanning.")
            Else
                Return Master.eLang.GetString(419, "Meta Data is not available for this movie. Try rescanning.")
            End If
        End If
    End Function

    ''' <summary>
    ''' Return the "best" or the "prefered language" audio stream of the videofile
    ''' </summary>
    ''' <param name="miFIA"><c>MediaInfo.Fileinfo</c> The Mediafile-container of the videofile</param>
    ''' <returns>The best <c>MediaInfo.Audio</c> stream information of the videofile</returns>
    ''' <remarks>
    ''' This is used to determine which audio stream information should be displayed in Ember main view (icon display)
    ''' The audiostream with most channels will be returned - if there are 2 or more streams which have the same "highest" channelcount then either the "DTSHD" stream or the one with highest bitrate will be returned
    ''' 
    ''' 2014/08/12 cocotus - Should work better: If there's more than one audiostream which highest channelcount, the one with highest bitrate or the DTSHD stream will be returned
    ''' </remarks>
    Public Shared Function GetBestAudio(ByVal miFIA As MediaContainers.Fileinfo, ByVal ForTV As Boolean) As MediaContainers.Audio
        '//
        ' Get the highest values from file info
        '\\

        Dim fiaOut As New MediaContainers.Audio
        Try
            Dim cmiFIA As New MediaContainers.Fileinfo

            Dim getPrefLanguage As Boolean = False
            Dim hasPrefLanguage As Boolean = False
            Dim prefLanguage As String = String.Empty
            Dim sinMostChannels As Single = 0
            Dim sinChans As Single = 0
            Dim sinMostBitrate As Single = 0
            Dim sinBitrate As Single = 0
            Dim sinCodec As String = String.Empty
            fiaOut.Codec = String.Empty
            fiaOut.Channels = String.Empty
            fiaOut.Language = String.Empty
            fiaOut.LongLanguage = String.Empty
            fiaOut.Bitrate = String.Empty

            If ForTV Then
                If Not String.IsNullOrEmpty(Master.eSettings.TVGeneralFlagLang) Then
                    getPrefLanguage = True
                    prefLanguage = Master.eSettings.TVGeneralFlagLang.ToLower
                End If
            Else
                If Not String.IsNullOrEmpty(Master.eSettings.MovieGeneralFlagLang) Then
                    getPrefLanguage = True
                    prefLanguage = Master.eSettings.MovieGeneralFlagLang.ToLower
                End If
            End If

            If getPrefLanguage AndAlso miFIA.StreamDetails.Audio.Where(Function(f) f.LongLanguage.ToLower = prefLanguage).Count > 0 Then
                For Each Stream As MediaContainers.Audio In miFIA.StreamDetails.Audio
                    If Stream.LongLanguage.ToLower = prefLanguage Then
                        cmiFIA.StreamDetails.Audio.Add(Stream)
                    End If
                Next
            Else
                cmiFIA.StreamDetails.Audio.AddRange(miFIA.StreamDetails.Audio)
            End If

            For Each miAudio As MediaContainers.Audio In cmiFIA.StreamDetails.Audio
                If Not String.IsNullOrEmpty(miAudio.Channels) Then
                    sinChans = NumUtils.ConvertToSingle(MediaInfo.FormatAudioChannel(miAudio.Channels))
                    sinBitrate = 0
                    If Integer.TryParse(miAudio.Bitrate, 0) Then
                        sinBitrate = CInt(miAudio.Bitrate)
                    End If
                    If sinChans >= sinMostChannels AndAlso (sinBitrate > sinMostBitrate OrElse miAudio.Codec.ToLower.Contains("dtshd") OrElse sinBitrate = 0) Then
                        If Integer.TryParse(miAudio.Bitrate, 0) Then
                            sinMostBitrate = CInt(miAudio.Bitrate)
                        End If
                        sinMostChannels = sinChans
                        fiaOut.Bitrate = miAudio.Bitrate
                        fiaOut.Channels = sinChans.ToString
                        fiaOut.Codec = miAudio.Codec
                        fiaOut.Language = miAudio.Language
                        fiaOut.LongLanguage = miAudio.LongLanguage
                    End If
                End If

                If ForTV Then
                    If Not String.IsNullOrEmpty(Master.eSettings.TVGeneralFlagLang) AndAlso miAudio.LongLanguage.ToLower = Master.eSettings.TVGeneralFlagLang.ToLower Then fiaOut.HasPreferred = True
                Else
                    If Not String.IsNullOrEmpty(Master.eSettings.MovieGeneralFlagLang) AndAlso miAudio.LongLanguage.ToLower = Master.eSettings.MovieGeneralFlagLang.ToLower Then fiaOut.HasPreferred = True
                End If
            Next

        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try
        Return fiaOut
    End Function

    Public Shared Function GetBestVideo(ByVal miFIV As MediaContainers.Fileinfo) As MediaContainers.Video
        '//
        ' Get the highest values from file info
        '\\

        Dim fivOut As New MediaContainers.Video
        Try
            Dim iWidest As Integer = 0
            Dim iWidth As Integer = 0

            'set some defaults to make it easy on ourselves
            fivOut.Width = String.Empty
            fivOut.Height = String.Empty
            fivOut.Aspect = String.Empty
            fivOut.Codec = String.Empty
            fivOut.Duration = String.Empty
            fivOut.Scantype = String.Empty
            fivOut.Language = String.Empty
            'cocotus, 2013/02 Added support for new MediaInfo-fields
            fivOut.Bitrate = String.Empty
            fivOut.MultiViewCount = String.Empty
            fivOut.MultiViewLayout = String.Empty
            fivOut.Filesize = 0
            'cocotus end

            For Each miVideo As MediaContainers.Video In miFIV.StreamDetails.Video
                If Not String.IsNullOrEmpty(miVideo.Width) Then
                    If Integer.TryParse(miVideo.Width, 0) Then
                        iWidth = Convert.ToInt32(miVideo.Width)
                    Else
                        logger.Warn("[GetBestVideo] Invalid width(not a number!) of videostream: " & miVideo.Width)
                    End If
                    If iWidth > iWidest Then
                        iWidest = iWidth
                        fivOut.Width = miVideo.Width
                        fivOut.Height = miVideo.Height
                        fivOut.Aspect = miVideo.Aspect
                        fivOut.Codec = miVideo.Codec
                        fivOut.Duration = miVideo.Duration
                        fivOut.Scantype = miVideo.Scantype
                        fivOut.HdrType = miVideo.HdrType
                        fivOut.Language = miVideo.Language

                        'cocotus, 2013/02 Added support for new MediaInfo-fields

                        'MultiViewCount (3D) handling, simply map field
                        fivOut.MultiViewCount = miVideo.MultiViewCount

                        'MultiViewLayout (3D) handling, simply map field
                        fivOut.MultiViewLayout = miVideo.MultiViewLayout

                        'FileSize handling, simply map field
                        fivOut.Filesize = miVideo.Filesize

                        'Bitrate handling, simply map field
                        fivOut.Bitrate = miVideo.Bitrate
                        'cocotus end

                    End If
                End If
            Next

        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try
        Return fivOut
    End Function

    Public Shared Function GetDimensionsFromVideo(ByVal fiRes As MediaContainers.Video) As String
        '//
        ' Get the dimension values of the video from the information provided by MediaInfo.dll
        '\\

        Dim result As String = String.Empty
        Try
            If Not String.IsNullOrEmpty(fiRes.Width) AndAlso Not String.IsNullOrEmpty(fiRes.Height) AndAlso Not String.IsNullOrEmpty(fiRes.Aspect) Then
                Dim iWidth As Integer = Convert.ToInt32(fiRes.Width)
                Dim iHeight As Integer = Convert.ToInt32(fiRes.Height)
                Dim sinADR As Single = NumUtils.ConvertToSingle(fiRes.Aspect)

                result = String.Format("{0}x{1} ({2})", iWidth, iHeight, sinADR.ToString("0.00"))
            End If
        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try

        Return result
    End Function

    Public Shared Function GetIMDBFromNonConf(ByVal sPath As String, ByVal isSingle As Boolean) As NonConf
        Dim tNonConf As New NonConf
        Dim dirPath As String = Directory.GetParent(sPath).FullName
        Dim lFiles As New List(Of String)

        If isSingle Then
            Try
                lFiles.AddRange(Directory.GetFiles(dirPath, "*.nfo"))
            Catch
            End Try
            Try
                lFiles.AddRange(Directory.GetFiles(dirPath, "*.info"))
            Catch
            End Try
        Else
            Dim fName As String = Path.GetFileNameWithoutExtension(FileUtils.Common.RemoveStackingMarkers(sPath)).ToLower
            Dim oName As String = Path.GetFileNameWithoutExtension(sPath)
            fName = If(fName.EndsWith("*"), fName, String.Concat(fName, "*"))
            oName = If(oName.EndsWith("*"), oName, String.Concat(oName, "*"))

            Try
                lFiles.AddRange(Directory.GetFiles(dirPath, String.Concat(fName, ".nfo")))
            Catch
            End Try
            Try
                lFiles.AddRange(Directory.GetFiles(dirPath, String.Concat(oName, ".nfo")))
            Catch
            End Try
            Try
                lFiles.AddRange(Directory.GetFiles(dirPath, String.Concat(fName, ".info")))
            Catch
            End Try
            Try
                lFiles.AddRange(Directory.GetFiles(dirPath, String.Concat(oName, ".info")))
            Catch
            End Try
        End If

        For Each sFile As String In lFiles
            Using srInfo As New StreamReader(sFile)
                Dim sInfo As String = srInfo.ReadToEnd
                Dim sIMDBID As String = Regex.Match(sInfo, "tt\d\d\d\d\d\d\d*", RegexOptions.Multiline Or RegexOptions.Singleline Or RegexOptions.IgnoreCase).ToString

                If Not String.IsNullOrEmpty(sIMDBID) Then
                    tNonConf.IMDBID = sIMDBID
                    'now lets try to see if the rest of the file is a proper nfo
                    If sInfo.ToLower.Contains("</movie>") Then
                        tNonConf.Text = APIXML.XMLToLowerCase(sInfo.Substring(0, sInfo.ToLower.IndexOf("</movie>") + 8))
                    End If
                    Exit For
                Else
                    sIMDBID = Regex.Match(sPath, "tt\d\d\d\d\d\d\d*", RegexOptions.Multiline Or RegexOptions.Singleline Or RegexOptions.IgnoreCase).ToString
                    If Not String.IsNullOrEmpty(sIMDBID) Then
                        tNonConf.IMDBID = sIMDBID
                    End If
                End If
            End Using
        Next
        Return tNonConf
    End Function

    Public Shared Function GetNfoPath_MovieSet(ByVal DBElement As Database.DBElement) As String
        For Each a In FileUtils.GetFilenameList.MovieSet(DBElement, Enums.ModifierType.MainNFO)
            If File.Exists(a) Then
                Return a
            End If
        Next

        Return String.Empty
    End Function
    ''' <summary>
    ''' Get the resolution of the video from the dimensions provided by MediaInfo.dll
    ''' </summary>
    ''' <param name="fiRes"></param>
    ''' <returns></returns>
    Public Shared Function GetResFromDimensions(ByVal fiRes As MediaContainers.Video) As String
        Dim iWidth As Integer
        Dim iHeight As Integer
        Dim resOut As String = String.Empty

        If Integer.TryParse(fiRes.Width, iWidth) AndAlso Integer.TryParse(fiRes.Height, iHeight) Then
            Select Case True
                    'exact
                Case iWidth = 7680 AndAlso iHeight = 4320   'UHD 8K
                    resOut = "4320"
                Case iWidth = 4096 AndAlso iHeight = 2160   'UHD 4K (cinema)
                    resOut = "2160"
                Case iWidth = 3840 AndAlso iHeight = 2160   'UHD 4K
                    resOut = "2160"
                Case iWidth = 2560 AndAlso iHeight = 1600   'WQXGA (16:10)
                    resOut = "1600"
                Case iWidth = 2560 AndAlso iHeight = 1440   'WQHD (16:9)
                    resOut = "1440"
                Case iWidth = 1920 AndAlso iHeight = 1200   'WUXGA (16:10)
                    resOut = "1200"
                Case iWidth = 1920 AndAlso iHeight = 1080   'HD1080 (16:9)
                    resOut = "1080"
                Case iWidth = 1680 AndAlso iHeight = 1050   'WSXGA+ (16:10)
                    resOut = "1050"
                Case iWidth = 1600 AndAlso iHeight = 900    'HD+ (16:9)
                    resOut = "900"
                Case iWidth = 1280 AndAlso iHeight = 720    'HD720 / WXGA (16:9)
                    resOut = "720"
                Case iWidth = 800 AndAlso iHeight = 480     'Rec. 601 plus a quarter (5:3)
                    resOut = "480"
                Case iWidth = 768 AndAlso iHeight = 576     'PAL
                    resOut = "576"
                Case iWidth = 720 AndAlso iHeight = 480     'Rec. 601 (3:2)
                    resOut = "480"
                Case iWidth = 720 AndAlso iHeight = 576     'PAL (DVD)
                    resOut = "576"
                Case iWidth = 720 AndAlso iHeight = 540     'half of 1080p (16:9)
                    resOut = "540"
                Case iWidth = 640 AndAlso iHeight = 480     'VGA (4:3)
                    resOut = "480"
                Case iWidth = 640 AndAlso iHeight = 360     'Wide 360p (16:9)
                    resOut = "360"
                Case iWidth = 480 AndAlso iHeight = 360     '360p (4:3, uncommon)
                    resOut = "360"
                Case iWidth = 426 AndAlso iHeight = 240     'NTSC widescreen (16:9)
                    resOut = "240"
                Case iWidth = 352 AndAlso iHeight = 240     'NTSC-standard VCD / super-long-play DVD (4:3)
                    resOut = "240"
                Case iWidth = 320 AndAlso iHeight = 240     'CGA / NTSC square pixel (4:3)
                    resOut = "240"
                Case iWidth = 256 AndAlso iHeight = 144     'One tenth of 1440p (16:9)
                    resOut = "144"
                Case Else
                    '
                    ' MAM: simple version, totally sufficient. Add new res at the end of the list if they become available (before "99999999" of course!)
                    ' Warning: this list needs to be sorted from lowest to highes resolution, else the search routine will go nuts!
                    '
                    Dim aVres() = New Dictionary(Of Integer, String) From
                        {
                        {426, "240"},
                        {480, "360"},
                        {640, "480"},
                        {720, "576"},
                        {1280, "720"},
                        {1920, "1080"},
                        {4096, "2160"},
                        {7680, "4320"},
                        {99999999, String.Empty}
                    }.ToArray
                    '
                    ' search appropriate horizontal resolution
                    ' Note: Array's last entry must be a ridiculous high number, else this loop will surely crash!
                    '
                    Dim i As Integer
                    While (aVres(i).Key < iWidth)
                        i = i + 1
                    End While
                    resOut = aVres(i).Value
            End Select

            If Not String.IsNullOrEmpty(resOut) AndAlso Not String.IsNullOrEmpty(fiRes.Scantype) Then
                Return String.Concat(resOut, If(fiRes.Scantype.ToLower = "progressive", "p", "i"))
            End If
        End If
        Return resOut
    End Function

    ''' <summary>
    ''' Deserializes NFO text. Kodi ignores empty tags, but the serializer rejects the whole file when a numeric tag is
    ''' empty (as written by Media Companion), so a file that fails is tried once more without its empty tags.
    ''' </summary>
    Private Shared Function DeserializeNfo(Of T)(ByVal text As String) As T
        Dim serializer As New XmlSerializer(GetType(T))
        Try
            Using reader As New StringReader(text)
                Return DirectCast(serializer.Deserialize(reader), T)
            End Using
        Catch ex As InvalidOperationException
            Dim withoutEmptyTags = RemoveEmptyTags(text)
            If withoutEmptyTags = text Then Throw
            Using reader As New StringReader(withoutEmptyTags)
                Return DirectCast(serializer.Deserialize(reader), T)
            End Using
        End Try
    End Function

    Private Shared Function RemoveEmptyTags(ByVal text As String) As String
        Dim previous As String
        Do
            previous = text
            text = Regex.Replace(text, "<([A-Za-z_][\w\-.]*)(\s[^<>]*)?(/>|(?<!/)>\s*</\1\s*>)", String.Empty)
        Loop While text <> previous
        Return text
    End Function

    Private Shared Function IsNfoExtension(ByVal filePath As String) As Boolean
        Dim extension = Path.GetExtension(filePath)
        Return extension.Equals(".nfo", StringComparison.OrdinalIgnoreCase) OrElse extension.Equals(".info", StringComparison.OrdinalIgnoreCase)
    End Function

    Public Shared Function IsConformingNFO_Movie(ByVal sPath As String) As Boolean
        Try
            If IsNfoExtension(sPath) AndAlso File.Exists(sPath) Then
                DeserializeNfo(Of MediaContainers.Movie)(File.ReadAllText(sPath))
                Return True
            End If
        Catch
        End Try
        Return False
    End Function

    Public Shared Function IsConformingNFO_TVEpisode(ByVal sPath As String) As Boolean
        Try
            If IsNfoExtension(sPath) AndAlso File.Exists(sPath) Then
                Using xmlSR As StreamReader = New StreamReader(sPath)
                    Return IsConformingEpisodeNfoContent(xmlSR.ReadToEnd())
                End Using
            End If
        Catch
        End Try
        Return False
    End Function

    Private Shared Function IsConformingEpisodeNfoContent(xml As String) As Boolean
        Try
            Dim matches = Regex.Matches(xml, "<episodedetails.*?>.*?</episodedetails>", RegexOptions.IgnoreCase Or RegexOptions.Singleline Or RegexOptions.IgnorePatternWhitespace)
            If matches.Count = 0 Then Return False
            For Each entry As Match In matches
                DeserializeNfo(Of MediaContainers.EpisodeDetails)(entry.Value)
            Next
            Return True
        Catch
            Return False
        End Try
    End Function

    Public Shared Function IsConformingNFO_TVShow(ByVal sPath As String) As Boolean
        Try
            If IsNfoExtension(sPath) AndAlso File.Exists(sPath) Then
                DeserializeNfo(Of MediaContainers.TVShow)(File.ReadAllText(sPath))
                Return True
            End If
        Catch
        End Try
        Return False
    End Function

    Public Shared Function LoadFromNFO_Movie(ByVal sPath As String, ByVal isSingle As Boolean) As MediaContainers.Movie
        Dim xmlMov As New MediaContainers.Movie

        If Not String.IsNullOrEmpty(sPath) Then
            Try
                If File.Exists(sPath) AndAlso Path.GetExtension(sPath).ToLower = ".nfo" Then
                    Using xmlSR As StreamReader = New StreamReader(sPath)
                        xmlMov = DeserializeNfo(Of MediaContainers.Movie)(xmlSR.ReadToEnd)
                        xmlMov = CleanNFO_Movies(xmlMov)
                    End Using
                Else
                    If Not String.IsNullOrEmpty(sPath) Then
                        Dim sReturn As New NonConf
                        sReturn = GetIMDBFromNonConf(sPath, isSingle)
                        xmlMov.UniqueIDs.IMDbId = sReturn.IMDBID
                        Try
                            If Not String.IsNullOrEmpty(sReturn.Text) Then
                                xmlMov = DeserializeNfo(Of MediaContainers.Movie)(sReturn.Text)
                                xmlMov.UniqueIDs.IMDbId = sReturn.IMDBID
                                xmlMov = CleanNFO_Movies(xmlMov)
                            End If
                        Catch
                        End Try
                    End If
                End If

            Catch ex As Exception
                LogUnreadableNfo(ex, sPath)
                xmlMov = New MediaContainers.Movie
                Try
                    Dim sReturn = GetIMDBFromNonConf(sPath, isSingle)
                    xmlMov.UniqueIDs.IMDbId = sReturn.IMDBID
                    If Not String.IsNullOrEmpty(sReturn.Text) Then
                        xmlMov = DeserializeNfo(Of MediaContainers.Movie)(sReturn.Text)
                        xmlMov.UniqueIDs.IMDbId = sReturn.IMDBID
                        xmlMov = CleanNFO_Movies(xmlMov)
                    End If
                Catch
                End Try
            End Try
        End If

        Return xmlMov
    End Function

    Public Shared Function LoadFromNFO_MovieSet(ByVal sPath As String) As MediaContainers.Movieset
        Dim xmlMovSet As New MediaContainers.Movieset

        If Not String.IsNullOrEmpty(sPath) Then
            Try
                If File.Exists(sPath) AndAlso Path.GetExtension(sPath).ToLower = ".nfo" Then
                    Using xmlSR As StreamReader = New StreamReader(sPath)
                        xmlMovSet = DeserializeNfo(Of MediaContainers.Movieset)(xmlSR.ReadToEnd)
                        xmlMovSet.Plot = xmlMovSet.Plot.Replace(vbCrLf, vbLf).Replace(vbLf, vbCrLf)
                    End Using
                End If

            Catch ex As Exception
                LogUnreadableNfo(ex, sPath)
                xmlMovSet = New MediaContainers.Movieset
            End Try
        End If

        Return xmlMovSet
    End Function

    Public Shared Function LoadFromNFO_TVEpisode(ByVal sPath As String, ByVal SeasonNumber As Integer, ByVal EpisodeNumber As Integer) As MediaContainers.EpisodeDetails
        Dim xmlEp As New MediaContainers.EpisodeDetails

        If Not String.IsNullOrEmpty(sPath) AndAlso SeasonNumber >= -1 Then
            Try
                If File.Exists(sPath) AndAlso Path.GetExtension(sPath).ToLower = ".nfo" Then
                    'better way to read multi-root xml??
                    Using xmlSR As StreamReader = New StreamReader(sPath)
                        Dim xmlStr As String = xmlSR.ReadToEnd
                        Dim rMatches As MatchCollection = Regex.Matches(xmlStr, "<episodedetails.*?>.*?</episodedetails>", RegexOptions.IgnoreCase Or RegexOptions.Singleline Or RegexOptions.IgnorePatternWhitespace)
                        If rMatches.Count = 1 Then
                            'only one episodedetail... assume it's the proper one
                            xmlEp = DeserializeNfo(Of MediaContainers.EpisodeDetails)(rMatches(0).Value)
                            xmlEp = CleanNFO_TVEpisodes(xmlEp)
                            If xmlEp.FileInfoSpecified Then
                                If xmlEp.FileInfo.StreamDetails.AudioSpecified Then
                                    For Each aStream In xmlEp.FileInfo.StreamDetails.Audio.Where(Function(f) f.LanguageSpecified AndAlso Not f.LongLanguageSpecified)
                                        aStream.LongLanguage = Localization.Languages.Get_Name_By_Alpha3(aStream.Language)
                                    Next
                                End If
                                If xmlEp.FileInfo.StreamDetails.SubtitleSpecified Then
                                    For Each sStream In xmlEp.FileInfo.StreamDetails.Subtitle.Where(Function(f) f.LanguageSpecified AndAlso Not f.LongLanguageSpecified)
                                        sStream.LongLanguage = Localization.Languages.Get_Name_By_Alpha3(sStream.Language)
                                    Next
                                End If
                            End If
                            Return xmlEp
                        ElseIf rMatches.Count > 1 Then
                            For Each xmlReg As Match In rMatches
                                xmlEp = DeserializeNfo(Of MediaContainers.EpisodeDetails)(xmlReg.Value)
                                xmlEp = CleanNFO_TVEpisodes(xmlEp)
                                If xmlEp.Episode = EpisodeNumber AndAlso xmlEp.Season = SeasonNumber Then
                                    Return xmlEp
                                End If
                            Next
                        End If
                    End Using
                End If

            Catch ex As Exception
                LogUnreadableNfo(ex, sPath)
            End Try
        End If

        Return New MediaContainers.EpisodeDetails
    End Function

    Public Shared Function LoadFromNFO_TVEpisode(ByVal sPath As String, ByVal SeasonNumber As Integer, ByVal Aired As String) As MediaContainers.EpisodeDetails
        Dim xmlEp As New MediaContainers.EpisodeDetails

        If Not String.IsNullOrEmpty(sPath) AndAlso SeasonNumber >= -1 Then
            Try
                If File.Exists(sPath) AndAlso Path.GetExtension(sPath).ToLower = ".nfo" Then
                    'better way to read multi-root xml??
                    Using xmlSR As StreamReader = New StreamReader(sPath)
                        Dim xmlStr As String = xmlSR.ReadToEnd
                        Dim rMatches As MatchCollection = Regex.Matches(xmlStr, "<episodedetails.*?>.*?</episodedetails>", RegexOptions.IgnoreCase Or RegexOptions.Singleline Or RegexOptions.IgnorePatternWhitespace)
                        If rMatches.Count = 1 Then
                            'only one episodedetail... assume it's the proper one
                            xmlEp = DeserializeNfo(Of MediaContainers.EpisodeDetails)(rMatches(0).Value)
                            xmlEp = CleanNFO_TVEpisodes(xmlEp)
                            If xmlEp.FileInfoSpecified Then
                                If xmlEp.FileInfo.StreamDetails.AudioSpecified Then
                                    For Each aStream In xmlEp.FileInfo.StreamDetails.Audio.Where(Function(f) f.LanguageSpecified AndAlso Not f.LongLanguageSpecified)
                                        aStream.LongLanguage = Localization.Languages.Get_Name_By_Alpha3(aStream.Language)
                                    Next
                                End If
                                If xmlEp.FileInfo.StreamDetails.SubtitleSpecified Then
                                    For Each sStream In xmlEp.FileInfo.StreamDetails.Subtitle.Where(Function(f) f.LanguageSpecified AndAlso Not f.LongLanguageSpecified)
                                        sStream.LongLanguage = Localization.Languages.Get_Name_By_Alpha3(sStream.Language)
                                    Next
                                End If
                            End If
                            Return xmlEp
                        ElseIf rMatches.Count > 1 Then
                            For Each xmlReg As Match In rMatches
                                xmlEp = DeserializeNfo(Of MediaContainers.EpisodeDetails)(xmlReg.Value)
                                xmlEp = CleanNFO_TVEpisodes(xmlEp)
                                If xmlEp.Aired = Aired AndAlso xmlEp.Season = SeasonNumber Then
                                    Return xmlEp
                                End If
                            Next
                        End If
                    End Using
                End If

            Catch ex As Exception
                LogUnreadableNfo(ex, sPath)
            End Try
        End If

        Return New MediaContainers.EpisodeDetails
    End Function

    Public Shared Function LoadFromNFO_TVShow(ByVal sPath As String) As MediaContainers.TVShow
        Dim xmlShow As New MediaContainers.TVShow

        If Not String.IsNullOrEmpty(sPath) Then
            Try
                If File.Exists(sPath) AndAlso Path.GetExtension(sPath).ToLower = ".nfo" Then
                    Using xmlSR As StreamReader = New StreamReader(sPath)
                        xmlShow = DeserializeNfo(Of MediaContainers.TVShow)(xmlSR.ReadToEnd)
                        xmlShow = CleanNFO_TVShow(xmlShow)
                    End Using
                End If

            Catch ex As Exception
                LogUnreadableNfo(ex, sPath)
            End Try

            Try
                Dim params As New List(Of Object)(New Object() {xmlShow})
                Dim doContinue As Boolean = True
                ModulesManager.Instance.RunGeneric(Enums.ModuleEventType.OnNFORead_TVShow, params, doContinue, False)

            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
            End Try
        End If

        Return xmlShow
    End Function

    ''' <summary>
    ''' Reading never changes the file, it may still be valid for Kodi or another program
    ''' </summary>
    Private Shared Sub LogUnreadableNfo(ByVal ex As Exception, ByVal sPath As String)
        logger.Warn(ex, String.Format("[NFO] Could not read ""{0}"", the file was left unchanged: {1}", sPath, If(ex.InnerException, ex).Message))
    End Sub

    ''' <summary>
    ''' Before a new NFO is saved: keeps an existing file that Ember cannot read as *.info instead of overwriting it
    ''' </summary>
    Private Shared Sub KeepUnreadableNfo(ByVal sPath As String, ByVal isConforming As Func(Of String, Boolean))
        Try
            If File.Exists(sPath) AndAlso Not isConforming(sPath) Then RenameToInfo(sPath)
        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try
    End Sub

    Private Shared Sub RenameToInfo(ByVal sPath As String)
        Try
            Dim i As Integer = 1
            Dim strNewName As String = String.Concat(FileUtils.Common.RemoveExtFromPath(sPath), ".info")
            'in case there is already a .info file
            If File.Exists(strNewName) Then
                Do
                    strNewName = String.Format("{0}({1}).info", FileUtils.Common.RemoveExtFromPath(sPath), i)
                    i += 1
                Loop While File.Exists(strNewName)
            End If
            My.Computer.FileSystem.RenameFile(sPath, Path.GetFileName(strNewName))
        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try
    End Sub

    Private Shared Sub ReorderPersons(ByRef lstPerson As List(Of MediaContainers.Person))
        Dim iOrder As Integer = 0
        For Each nPerson In lstPerson
            nPerson.Order = iOrder
            iOrder += 1
        Next
    End Sub

    Public Shared Sub SaveToNFO_Movie(ByRef tDBElement As Database.DBElement, ByVal ForceFileCleanup As Boolean)
        Try
            Try
                Dim params As New List(Of Object)(New Object() {tDBElement})
                Dim doContinue As Boolean = True
                ModulesManager.Instance.RunGeneric(Enums.ModuleEventType.OnNFOSave_Movie, params, doContinue, False)
                If Not doContinue Then Return
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
            End Try

            If tDBElement.FilenameSpecified Then
                Dim nfoPaths = FileUtils.GetFilenameList.Movie(tDBElement, Enums.ModifierType.MainNFO)
                'read before the cleanup, it can delete the same files
                Dim existingNfos = nfoPaths.Distinct().ToDictionary(Function(f) f, Function(f) NfoExtras.ReadRoot(f, "movie"))

                'cleanup old NFOs if needed
                If ForceFileCleanup Then DeleteNFO_Movie(tDBElement, ForceFileCleanup)

                'Create a clone of MediaContainer to prevent changes on database data that only needed in NFO
                Dim tMovie As MediaContainers.Movie = CType(tDBElement.Movie.CloneDeep, MediaContainers.Movie)
                For Each existing In existingNfos.Values
                    NfoExtras.KeepActorIds(tMovie.Actors, existing)
                Next

                Dim xmlSer As New XmlSerializer(GetType(MediaContainers.Movie))
                Dim doesExist As Boolean = False
                Dim fAtt As New FileAttributes
                Dim fAttWritable As Boolean = True

                'YAMJ support
                If Master.eSettings.MovieUseYAMJ AndAlso Master.eSettings.MovieNFOYAMJ Then
                    If tMovie.UniqueIDs.TMDbIdSpecified Then
                        tMovie.UniqueIDs.TMDbId = -1
                    End If
                End If

                'digit grouping symbol for Votes count
                If Master.eSettings.GeneralDigitGrpSymbolVotes Then
                    Dim nRating = tMovie.Ratings.GetDefaultRating()
                    If nRating IsNot Nothing AndAlso nRating.ValueSpecified AndAlso nRating.VotesSpecified AndAlso Master.eSettings.MovieScraperRatingVotesWriteNode Then
                        Dim vote As String = Double.Parse(tMovie.Votes, Globalization.CultureInfo.InvariantCulture).ToString("N0", Globalization.CultureInfo.CurrentCulture)
                        If vote IsNot Nothing Then tMovie.Votes = vote
                    End If
                End If

                For Each a In nfoPaths
                    If Not Master.eSettings.GeneralOverwriteNfo Then
                        KeepUnreadableNfo(a, AddressOf IsConformingNFO_Movie)
                    End If

                    doesExist = File.Exists(a)
                    If Not doesExist OrElse (Not CBool(File.GetAttributes(a) And FileAttributes.ReadOnly)) Then
                        If doesExist Then
                            fAtt = File.GetAttributes(a)
                            Try
                                File.SetAttributes(a, FileAttributes.Normal)
                            Catch ex As Exception
                                fAttWritable = False
                            End Try
                        End If
                        Using xmlSW As New Utf8StringWriter
                            tDBElement.NfoPath = a
                            xmlSer.Serialize(xmlSW, tMovie)
                            Dim content = NfoExtras.KeepUnknownTags(GetType(MediaContainers.Movie), "movie", xmlSW.ToString, existingNfos(a))
                            'a file that already has the same content is not written again
                            If Not doesExist OrElse Not File.ReadAllBytes(a).SequenceEqual(New Text.UTF8Encoding(False).GetBytes(content)) Then File.WriteAllText(a, content)
                        End Using
                        If doesExist And fAttWritable Then File.SetAttributes(a, fAtt)
                    End If
                Next
            End If

        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try
    End Sub

    Public Shared Sub SaveToNFO_MovieSet(ByRef tDBElement As Database.DBElement)
        Try
            'Try
            '    Dim params As New List(Of Object)(New Object() {moviesetToSave})
            '    Dim doContinue As Boolean = True
            '    ModulesManager.Instance.RunGeneric(Enums.ModuleEventType.OnMovieSetNFOSave, params, doContinue, False)
            '    If Not doContinue Then Return
            'Catch ex As Exception
            'End Try

            If Not String.IsNullOrEmpty(tDBElement.MovieSet.Title) Then
                If tDBElement.MovieSet.TitleHasChanged Then DeleteNFO_MovieSet(tDBElement, False, True)

                Dim xmlSer As New XmlSerializer(GetType(MediaContainers.Movieset))
                Dim doesExist As Boolean = False
                Dim fAtt As New FileAttributes
                Dim fAttWritable As Boolean = True

                For Each a In FileUtils.GetFilenameList.MovieSet(tDBElement, Enums.ModifierType.MainNFO)
                    'a new movie set has no folder yet
                    Directory.CreateDirectory(Path.GetDirectoryName(a))
                    'If Not Master.eSettings.GeneralOverwriteNfo Then
                    '    RenameNonConfNfo(a, False)
                    'End If

                    doesExist = File.Exists(a)
                    If Not doesExist OrElse (Not CBool(File.GetAttributes(a) And FileAttributes.ReadOnly)) Then
                        If doesExist Then
                            fAtt = File.GetAttributes(a)
                            Try
                                File.SetAttributes(a, FileAttributes.Normal)
                            Catch ex As Exception
                                fAttWritable = False
                            End Try
                        End If
                        Using xmlSW As New StreamWriter(a)
                            tDBElement.NfoPath = a
                            xmlSer.Serialize(xmlSW, tDBElement.MovieSet)
                        End Using
                        If doesExist And fAttWritable Then File.SetAttributes(a, fAtt)
                    End If
                Next

                NfoExtras.SaveSetNfo(tDBElement.MovieSet)
            End If

        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try
    End Sub

    Public Shared Sub SaveToNFO_TVEpisode(ByRef tDBElement As Database.DBElement)
        SaveToNFO_TVEpisode(tDBElement, Nothing)
    End Sub

    Friend Shared Sub SaveToNFO_TVEpisode(ByRef tDBElement As Database.DBElement, timings As Database.EpisodeSaveTimings)
        Try
            If Not tDBElement.FilenameSpecified Then Return

            Dim fileCheckStart = If(timings Is Nothing, 0L, Stopwatch.GetTimestamp())
            Dim nfoPaths = FileUtils.GetFilenameList.TVEpisode(tDBElement, Enums.ModifierType.EpisodeNFO)
            If timings IsNot Nothing Then timings.NfoFileChecks += Stopwatch.GetTimestamp() - fileCheckStart
            If nfoPaths.Count = 0 Then Return

            'Every configured destination holds all episodes sharing the file.
            Dim episodes = BuildEpisodeNfos(tDBElement, timings)
            Dim destinations = nfoPaths.Select(Function(f) (Path:=f, Episodes:=episodes, IsMain:=True)).ToList

            'Kodi 22 only reads the first episode of such an NFO and expects an additional one for each episode.
            If Master.eSettings.TVUseFrodo AndAlso Master.eSettings.TVEpisodeNFOFrodo Then
                Dim videoPath = tDBElement.Filename
                For Each group In episodes.GroupBy(Function(f) NfoExtras.GetEpisodeNfoPath(videoPath, f.Season, f.Episode)).Where(Function(f) f.Key.Length > 0)
                    'A single episode only has one left if the file held several episodes before, Kodi would keep reading it.
                    If episodes.Count > 1 OrElse File.Exists(group.Key) Then destinations.Add((group.Key, group.Take(1).ToList, False))
                Next
            End If

            Dim overwrite = Master.eSettings.GeneralOverwriteNfo
            For Each item In destinations
                Dim destination = item.Path
                fileCheckStart = If(timings Is Nothing, 0L, Stopwatch.GetTimestamp())
                Dim existingBytes As Byte() = Nothing
                Try
                    existingBytes = File.ReadAllBytes(destination)
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse
                    TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException OrElse TypeOf ex Is System.Security.SecurityException
                    'An unavailable comparison retains the normal save path.
                End Try
                Dim doesExist = existingBytes IsNot Nothing OrElse File.Exists(destination)
                Dim payload = CombineEpisodeNfos(item.Episodes, existingBytes)

                Dim recognizedExtension = IsNfoExtension(destination)
                If existingBytes IsNot Nothing AndAlso (overwrite OrElse recognizedExtension) AndAlso existingBytes.SequenceEqual(payload) Then
                    If Not CBool(File.GetAttributes(destination) And FileAttributes.ReadOnly) Then
                        If item.IsMain Then tDBElement.NfoPath = destination
                        If timings IsNot Nothing Then timings.NfoUnchanged += 1
                    End If
                    If timings IsNot Nothing Then timings.NfoFileChecks += Stopwatch.GetTimestamp() - fileCheckStart
                    Continue For
                End If

                If doesExist AndAlso Not overwrite Then
                    'Reuse the existing bytes for validation instead of reading the file a second time.
                    If existingBytes Is Nothing Then
                        KeepUnreadableNfo(destination, AddressOf IsConformingNFO_TVEpisode)
                        doesExist = File.Exists(destination)
                    Else
                        Dim conforming As Boolean = False
                        If recognizedExtension Then
                            Using existingReader As New StreamReader(New MemoryStream(existingBytes))
                                conforming = IsConformingEpisodeNfoContent(existingReader.ReadToEnd())
                            End Using
                        End If
                        If Not conforming Then
                            RenameToInfo(destination)
                            doesExist = File.Exists(destination)
                        End If
                    End If
                End If

                Dim attributes = If(doesExist, File.GetAttributes(destination), FileAttributes.Normal)
                If doesExist AndAlso CBool(attributes And FileAttributes.ReadOnly) Then
                    If timings IsNot Nothing Then timings.NfoFileChecks += Stopwatch.GetTimestamp() - fileCheckStart
                    Continue For
                End If

                Dim attributesWritable As Boolean = True
                If doesExist Then
                    Try
                        File.SetAttributes(destination, FileAttributes.Normal)
                    Catch ex As Exception
                        attributesWritable = False
                    End Try
                End If
                If timings IsNot Nothing Then timings.NfoFileChecks += Stopwatch.GetTimestamp() - fileCheckStart

                If item.IsMain Then tDBElement.NfoPath = destination
                Dim writeStart = If(timings Is Nothing, 0L, Stopwatch.GetTimestamp())
                File.WriteAllBytes(destination, payload)
                If timings IsNot Nothing Then timings.NfoWrites += Stopwatch.GetTimestamp() - writeStart
                If doesExist AndAlso attributesWritable Then
                    fileCheckStart = If(timings Is Nothing, 0L, Stopwatch.GetTimestamp())
                    File.SetAttributes(destination, attributes)
                    If timings IsNot Nothing Then timings.NfoFileChecks += Stopwatch.GetTimestamp() - fileCheckStart
                End If
            Next

        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try
    End Sub

    ''' <summary>
    ''' True if each episode of a file with several episodes gets its own NFO as well
    ''' </summary>
    Public Shared ReadOnly Property UsesEpisodeNfos As Boolean
        Get
            Return Master.eSettings.TVUseFrodo AndAlso Master.eSettings.TVEpisodeNFOFrodo
        End Get
    End Property

    ''' <summary>
    ''' The video files with several episodes, each with the ID of one of its episodes
    ''' </summary>
    Public Shared Function GetFilesWithSeveralEpisodes() As List(Of KeyValuePair(Of Long, String))
        Dim files As New List(Of KeyValuePair(Of Long, String))
        Using command As SQLite.SQLiteCommand = Master.DB.MyVideosDBConn.CreateCommand()
            command.CommandText = "SELECT MIN(episode.idEpisode), files.strFilename FROM episode INNER JOIN files ON files.idFile = episode.idFile GROUP BY episode.idFile HAVING COUNT(DISTINCT episode.Season || 'x' || episode.Episode) > 1 ORDER BY files.strFilename"
            Using reader As SQLite.SQLiteDataReader = command.ExecuteReader()
                While reader.Read()
                    files.Add(New KeyValuePair(Of Long, String)(reader.GetInt64(0), reader.GetString(1)))
                End While
            End Using
        End Using
        Return files
    End Function

    ''' <summary>
    ''' Creates the missing NFOs of single episodes for a file with several episodes. Existing files and the database are not changed.
    ''' </summary>
    ''' <returns>The number of new files, or -1 if the video is not available or a file could not be created</returns>
    Public Shared Function AddMissingEpisodeNfos(ByVal idEpisode As Long) As Integer
        Dim videoPath = String.Empty
        Try
            Dim dbElement = Master.DB.Load_TVEpisode(idEpisode, False)
            videoPath = dbElement.Filename
            If Not File.Exists(videoPath) Then
                logger.Warn("[NFO] No episode NFOs for ""{0}"", the video is not available", videoPath)
                Return -1
            End If

            Dim count = 0
            For Each group In BuildEpisodeNfos(dbElement, Nothing).GroupBy(Function(f) NfoExtras.GetEpisodeNfoPath(videoPath, f.Season, f.Episode)).Where(Function(f) f.Key.Length > 0)
                If File.Exists(group.Key) Then Continue For
                Dim payload = CombineEpisodeNfos(group.Take(1).ToList, Nothing)
                Using target As New FileStream(group.Key, FileMode.CreateNew, FileAccess.Write)
                    target.Write(payload, 0, payload.Length)
                End Using
                count += 1
            Next
            Return count
        Catch ex As Exception
            logger.Error(ex, String.Format("[NFO] The episode NFOs of ""{0}"" could not be created", videoPath))
            Return -1
        End Try
    End Function

    Private Shared Function BuildEpisodeNfos(tDBElement As Database.DBElement, timings As Database.EpisodeSaveTimings) As List(Of (Season As Integer, Episode As Integer, Text As String))
        Dim episodes As New List(Of MediaContainers.EpisodeDetails)
        Dim lookupStart = If(timings Is Nothing, 0L, Stopwatch.GetTimestamp())
        Using command As SQLite.SQLiteCommand = Master.DB.MyVideosDBConn.CreateCommand()
            command.CommandText = "SELECT idEpisode FROM episode WHERE idEpisode <> (?) AND idFile IN (SELECT idFile FROM files WHERE strFilename = (?)) ORDER BY Episode"
            command.Parameters.Add("parID", DbType.Int64, 0, "idEpisode").Value = tDBElement.ID
            command.Parameters.Add("parFilename", DbType.String, 0, "strFilename").Value = tDBElement.Filename
            Using reader As SQLite.SQLiteDataReader = command.ExecuteReader()
                While reader.Read()
                    episodes.Add(Master.DB.Load_TVEpisode(Convert.ToInt64(reader("idEpisode")), False).TVEpisode)
                End While
            End Using
        End Using
        If timings IsNot Nothing Then timings.NfoLookup += Stopwatch.GetTimestamp() - lookupStart

        'Clone the incoming episode so NFO-only settings cannot modify database data.
        episodes.Add(CType(tDBElement.TVEpisode.CloneDeep(), MediaContainers.EpisodeDetails))
        Dim serializer As New XmlSerializer(GetType(MediaContainers.EpisodeDetails))
        Dim namespaces As New XmlSerializerNamespaces
        namespaces.Add(String.Empty, String.Empty)
        Dim texts As New List(Of (Season As Integer, Episode As Integer, Text As String))
        For Each episode In episodes.OrderBy(Function(s) s.Season).OrderBy(Function(e) e.Episode)
            If Master.eSettings.GeneralDigitGrpSymbolVotes Then
                Dim rating = episode.Ratings.GetDefaultRating()
                If rating IsNot Nothing AndAlso rating.ValueSpecified AndAlso rating.VotesSpecified AndAlso Master.eSettings.TVScraperRatingVotesWriteNode Then
                    episode.Votes = Double.Parse(episode.Votes, Globalization.CultureInfo.InvariantCulture).ToString("N0", Globalization.CultureInfo.CurrentCulture)
                End If
            End If
            If Not Master.eSettings.TVScraperUseDisplaySeasonEpisode Then
                episode.DisplayEpisode = -1
                episode.DisplaySeason = -1
            End If
            Using writer As New Utf8StringWriter
                serializer.Serialize(writer, episode, namespaces)
                texts.Add((episode.Season, episode.Episode, writer.ToString()))
            End Using
        Next
        Return texts
    End Function

    Private Shared Function CombineEpisodeNfos(episodes As List(Of (Season As Integer, Episode As Integer, Text As String)), existingBytes As Byte()) As Byte()
        Dim existing As New List(Of Xml.Linq.XElement)
        If existingBytes IsNot Nothing Then
            Using reader As New StreamReader(New MemoryStream(existingBytes))
                existing = NfoExtras.ReadRoots(reader.ReadToEnd(), "episodedetails")
            End Using
        End If

        Dim builder As New StringBuilder
        For Each episode In episodes
            Dim season = episode.Season.ToString(Globalization.CultureInfo.InvariantCulture)
            Dim number = episode.Episode.ToString(Globalization.CultureInfo.InvariantCulture)
            Dim previous = existing.FirstOrDefault(Function(f) f.Element("season")?.Value.Trim = season AndAlso f.Element("episode")?.Value.Trim = number)
            Dim text = NfoExtras.KeepUnknownTags(GetType(MediaContainers.EpisodeDetails), "episodedetails", episode.Text, previous)
            If builder.Length > 0 Then
                builder.Append(Environment.NewLine)
                text = text.Remove(0, text.IndexOf(Environment.NewLine) + 1)
            End If
            builder.Append(text)
        Next
        Return Encoding.UTF8.GetBytes(builder.ToString())
    End Function

    Public Shared Sub SaveToNFO_TVShow(ByRef tDBElement As Database.DBElement)
        Try
            Dim params As New List(Of Object)(New Object() {tDBElement})
            Dim doContinue As Boolean = True
            ModulesManager.Instance.RunGeneric(Enums.ModuleEventType.OnNFOSave_TVShow, params, doContinue, False)
            If Not doContinue Then Return
        Catch ex As Exception
        End Try

        Try
            If tDBElement.ShowPathSpecified Then
                'Create a clone of MediaContainer to prevent changes on database data that only needed in NFO
                Dim tTVShow As MediaContainers.TVShow = CType(tDBElement.TVShow.CloneDeep, MediaContainers.TVShow)

                Dim xmlSer As New XmlSerializer(GetType(MediaContainers.TVShow))
                Dim doesExist As Boolean = False
                Dim fAtt As New FileAttributes
                Dim fAttWritable As Boolean = True

                'Boxee support
                If Master.eSettings.TVUseBoxee Then
                    If tTVShow.UniqueIDs.TVDbIdSpecified() Then
                        tTVShow.BoxeeTVDb = tTVShow.UniqueIDs.TVDbId
                        tTVShow.BlankId()
                    End If
                End If

                'digit grouping symbol for Votes count
                If Master.eSettings.GeneralDigitGrpSymbolVotes Then
                    Dim nRating = tTVShow.Ratings.GetDefaultRating()
                    If nRating IsNot Nothing AndAlso nRating.ValueSpecified AndAlso nRating.VotesSpecified AndAlso Master.eSettings.TVScraperRatingVotesWriteNode Then
                        Dim vote As String = Double.Parse(tTVShow.Votes, Globalization.CultureInfo.InvariantCulture).ToString("N0", Globalization.CultureInfo.CurrentCulture)
                        If vote IsNot Nothing Then tTVShow.Votes = vote
                    End If
                End If

                For Each a In FileUtils.GetFilenameList.TVShow(tDBElement, Enums.ModifierType.MainNFO)
                    Dim existingNfo = NfoExtras.ReadRoot(a, "tvshow")
                    NfoExtras.KeepActorIds(tTVShow.Actors, existingNfo)
                    If Not Master.eSettings.GeneralOverwriteNfo Then
                        KeepUnreadableNfo(a, AddressOf IsConformingNFO_TVShow)
                    End If

                    doesExist = File.Exists(a)
                    If Not doesExist OrElse (Not CBool(File.GetAttributes(a) And FileAttributes.ReadOnly)) Then

                        If doesExist Then
                            fAtt = File.GetAttributes(a)
                            Try
                                File.SetAttributes(a, FileAttributes.Normal)
                            Catch ex As Exception
                                fAttWritable = False
                            End Try
                        End If

                        Using xmlSW As New Utf8StringWriter
                            tDBElement.NfoPath = a
                            xmlSer.Serialize(xmlSW, tTVShow)
                            File.WriteAllText(a, NfoExtras.KeepUnknownTags(GetType(MediaContainers.TVShow), "tvshow", xmlSW.ToString, existingNfo))
                        End Using

                        If doesExist And fAttWritable Then File.SetAttributes(a, fAtt)
                    End If
                Next
            End If
        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try
    End Sub

#End Region 'Methods

#Region "Nested Types"

    Public Class NonConf

#Region "Properties"

        Public Property IMDBID() As String = String.Empty

        Public Property Text() As String = String.Empty

#End Region 'Properties

    End Class

    Public Class KnownEpisode

#Region "Properties"

        Public Property AiredDate() As String = String.Empty

        Public Property Episode() As Integer = -1

        Public Property EpisodeAbsolute() As Integer = -1

        Public Property EpisodeCombined() As Double = -1

        Public Property EpisodeDVD() As Double = -1

        Public Property Season() As Integer = -1

        Public Property SeasonCombined() As Integer = -1

        Public Property SeasonDVD() As Integer = -1

#End Region 'Properties

    End Class

    Public NotInheritable Class Utf8StringWriter
        Inherits StringWriter
        Public Overloads Overrides ReadOnly Property Encoding() As Encoding
            Get
                Return Encoding.UTF8
            End Get
        End Property
    End Class

#End Region 'Nested Types

End Class
