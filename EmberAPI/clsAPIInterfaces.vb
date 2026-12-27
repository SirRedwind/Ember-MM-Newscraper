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

Public Class Interfaces

#Region "Nested Interfaces"

    ' Interfaces for external Modules
    Public Interface GenericModule

#Region "Events"

        Event GenericEvent(ByVal mType As Enums.ModuleEventType, ByRef _params As List(Of Object))
        Event ModuleSettingsChanged()
        Event ModuleSetupChanged(ByVal Name As String, ByVal State As Boolean, ByVal diffOrder As Integer)
        Event SetupNeedsRestart()

#End Region 'Events

#Region "Properties"

        Property Enabled() As Boolean
        ReadOnly Property IsBusy() As Boolean
        ReadOnly Property ModuleName() As String
        ReadOnly Property ModuleType() As List(Of Enums.ModuleEventType)
        ReadOnly Property ModuleVersion() As String

#End Region 'Properties

#Region "Methods"

        Sub Init(ByVal sAssemblyName As String, ByVal sExecutable As String)
        Function InjectSetup() As Containers.SettingsPanel
        Function RunGeneric(ByVal mType As Enums.ModuleEventType, ByRef _params As List(Of Object), ByRef _singleobjekt As Object, ByRef _dbelement As Database.DBElement) As ModuleResult
        Sub SaveSetup(ByVal DoDispose As Boolean)

#End Region 'Methods

    End Interface

    Public Interface ScraperModule_Data_Movie

#Region "Events"

        Event ModuleSettingsChanged()
        Event ScraperEvent(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
        Event ScraperSetupChanged(ByVal name As String, ByVal State As Boolean, ByVal difforder As Integer)
        Event SetupNeedsRestart()

#End Region 'Events

#Region "Properties"

        ReadOnly Property ModuleName() As String
        ReadOnly Property ModuleVersion() As String
        Property ScraperEnabled() As Boolean

#End Region 'Properties

#Region "Methods"

        Sub ScraperOrderChanged()
        Function GetMovieStudio(ByRef DBMovie As Database.DBElement, ByRef sStudio As List(Of String)) As ModuleResult
        Function GetTMDbIdByIMDbId(ByVal imdbId As String, ByRef tmdbId As Integer) As ModuleResult
        Sub Init(ByVal sAssemblyName As String)
        Function InjectSetupScraper() As Containers.SettingsPanel
        Sub SaveSetupScraper(ByVal DoDispose As Boolean)
        ''' <summary>
        ''' 
        ''' </summary>
        ''' <param name="oDBElement">Clone of original DBMovie. To fill with new IMDB or TMDB ID's for subsequent scrapers.</param>
        ''' <param name="ScrapeType">What kind of data is being requested from the scrape(global scraper settings)</param>
        ''' <param name="ScrapeOptions"></param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Function Scraper_Movie(ByRef oDBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByRef ScrapeType As Enums.ScrapeType, ByRef ScrapeOptions As Structures.ScrapeOptions) As ModuleResult_Data_Movie

#End Region 'Methods

    End Interface

    ' Prepared fetches use captured inputs and return a private result without affecting the scrape chain.
    ' An IMDb or confirmed-ID fetch cannot publish identity changes. A TMDb-ID fetch may publish IDs.
    Public Interface MovieMetadataByIMDbId
        Function PrepareMovieFetch(imdbId As String, language As String, options As Structures.ScrapeOptions,
                                   cancellationPending As Func(Of Boolean)) As Func(Of ModuleResult_Data_Movie)
    End Interface

    Public Interface MovieMetadataByTMDbId
        Function PrepareMovieFetch(tmdbId As Integer, language As String, options As Structures.ScrapeOptions,
                                   cancellationPending As Func(Of Boolean)) As Func(Of ModuleResult_Data_Movie)
    End Interface

    Public Interface MovieMetadataByConfirmedIds
        Function PrepareMovieFetch(imdbId As String, tmdbId As Integer, options As Structures.ScrapeOptions,
                                   cancellationPending As Func(Of Boolean)) As Func(Of ModuleResult_Data_Movie)
    End Interface

    Public Interface CancellableMovieMetadataProvider
        Function ScrapeMovie(ByRef movie As Database.DBElement, ByRef modifiers As Structures.ScrapeModifiers,
                             ByRef scrapeType As Enums.ScrapeType, ByRef options As Structures.ScrapeOptions,
                             cancellationPending As Func(Of Boolean)) As ModuleResult_Data_Movie
    End Interface

    Public Interface CancellableMovieSetMetadataProvider
        Function ScrapeMovieSet(ByRef movieSet As Database.DBElement, ByRef modifiers As Structures.ScrapeModifiers,
                                ByRef scrapeType As Enums.ScrapeType, ByRef options As Structures.ScrapeOptions,
                                cancellationPending As Func(Of Boolean)) As ModuleResult_Data_MovieSet
    End Interface

    Public Interface ScraperModule_Data_MovieSet

#Region "Events"

        Event ModuleSettingsChanged()
        Event ScraperEvent(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
        Event ScraperSetupChanged(ByVal name As String, ByVal State As Boolean, ByVal difforder As Integer)
        Event SetupNeedsRestart()

#End Region 'Events

#Region "Properties"

        ReadOnly Property ModuleName() As String
        ReadOnly Property ModuleVersion() As String
        Property ScraperEnabled() As Boolean

#End Region 'Properties

#Region "Methods"

        Sub ScraperOrderChanged()
        Function GetTMDbCollectionId(ByVal imdbIdOrTmdbId As String, ByRef tmdbCollectionId As Integer) As ModuleResult
        Sub Init(ByVal sAssemblyName As String)
        Function InjectSetupScraper() As Containers.SettingsPanel
        Sub SaveSetupScraper(ByVal DoDispose As Boolean)
        ''' <summary>
        ''' 
        ''' </summary>
        ''' <param name="oDBElement">Clone of original DBMovieSet. To fill with new TMDB ID's for subsequent scrapers.</param>
        ''' <param name="ScrapeModifiers"></param>
        ''' <param name="ScrapeType"></param>
        ''' <param name="ScrapeOptions"></param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Function Scraper(ByRef oDBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByRef ScrapeType As Enums.ScrapeType, ByRef ScrapeOptions As Structures.ScrapeOptions) As ModuleResult_Data_MovieSet

#End Region 'Methods

    End Interface

    Public Interface ScraperModule_Data_TV

#Region "Events"

        Event ModuleSettingsChanged()
        Event ScraperEvent(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
        Event ScraperSetupChanged(ByVal name As String, ByVal State As Boolean, ByVal difforder As Integer)
        Event SetupNeedsRestart()

#End Region 'Events

#Region "Properties"

        ReadOnly Property ModuleName() As String
        ReadOnly Property ModuleVersion() As String
        Property ScraperEnabled() As Boolean

#End Region 'Properties

#Region "Methods"

        Sub ScraperOrderChanged()
        Sub Init(ByVal sAssemblyName As String)
        Function InjectSetupScraper() As Containers.SettingsPanel
        Sub SaveSetupScraper(ByVal DoDispose As Boolean)
        ''' <summary>
        ''' 
        ''' </summary>
        ''' <param name="oDBTV">Clone of original DBTV. To fill with new TVDB, IMDB or TMDB ID's for subsequent scrapers.</param>
        ''' <param name="ScrapeType">What kind of data is being requested from the scrape(global scraper settings)</param>
        ''' <param name="ScrapeOptions"></param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Function Scraper_TVShow(ByRef oDBTV As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByRef ScrapeType As Enums.ScrapeType, ByRef ScrapeOptions As Structures.ScrapeOptions) As ModuleResult_Data_TVShow
        ''' <summary>
        ''' Get single episode information
        ''' </summary>
        ''' <param name="oDBElement"></param>
        ''' <param name="ScrapeOptions"></param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Function Scraper_TVEpisode(ByRef oDBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions) As ModuleResult_Data_TVEpisode
        ''' <summary>
        ''' Get single season information
        ''' </summary>
        ''' <param name="oDBElement"></param>
        ''' <param name="ScrapeOptions"></param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Function Scraper_TVSeason(ByRef oDBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions) As ModuleResult_Data_TVSeason

#End Region 'Methods

    End Interface

    Public Interface CancellableTVMetadataProvider
        Function ScrapeTVShow(ByRef show As Database.DBElement, ByRef modifiers As Structures.ScrapeModifiers,
                              ByRef scrapeType As Enums.ScrapeType, ByRef options As Structures.ScrapeOptions,
                              cancellationPending As Func(Of Boolean)) As ModuleResult_Data_TVShow
        Function ScrapeTVEpisode(ByRef episode As Database.DBElement, options As Structures.ScrapeOptions,
                                 cancellationPending As Func(Of Boolean)) As ModuleResult_Data_TVEpisode
        Function ScrapeTVSeason(ByRef season As Database.DBElement, options As Structures.ScrapeOptions,
                                cancellationPending As Func(Of Boolean)) As ModuleResult_Data_TVSeason
    End Interface

    ' Preparation captures request inputs without fetching. The delegate returns only public show ratings
    ' and must not change identity, stop the provider chain, or interact with the UI.
    Public Interface TVShowPublicRatingsByConfirmedIds
        Function PrepareTVShowRatingsFetch(ids As MediaContainers.UniqueidContainer, options As Structures.ScrapeOptions,
                                           cancellationPending As Func(Of Boolean)) As Func(Of ModuleResult_Data_TVShow)
    End Interface

    ' A confirmed-ID show fetch may return new IDs and title information. It runs last in a batch
    ' and returns its data without mutating the input, searching for a show, or interacting with the UI.
    Public Interface TVShowMetadataByConfirmedId
        Function PrepareConfirmedTVShowFetch(ids As MediaContainers.UniqueidContainer, language As String, options As Structures.ScrapeOptions,
                                             cancellationPending As Func(Of Boolean)) As Func(Of ModuleResult_Data_TVShow)
    End Interface

    ' A catalog fetch uses its confirmed parent ID without identification or UI interaction.
    ' A leading provider must preserve the following provider's own catalog ID. Additional
    ' requests can overlap only after the leading provider finishes and a shared slot is free.
    Public Interface TVShowEpisodeCatalogByConfirmedId
        ReadOnly Property CanLeadEpisodeCatalogBatch As Boolean
        Function PrepareConfirmedEpisodeCatalogFetch(ids As MediaContainers.UniqueidContainer, language As String,
                                                      modifiers As Structures.ScrapeModifiers, options As Structures.ScrapeOptions,
                                                      cancellationPending As Func(Of Boolean),
                                                      tryReserveSecondRequest As Func(Of IDisposable)) As Func(Of ModuleResult_Data_TVShow)
    End Interface

    ' Prepared child requests must be independent of preceding provider results, use confirmed
    ' identity and coordinates, and perform no identification, UI interaction or chain termination.
    Public Interface TVEpisodeMetadataByConfirmedId
        Function PrepareConfirmedEpisodeFetch(item As Database.DBElement, options As Structures.ScrapeOptions,
                                               cancellationPending As Func(Of Boolean)) As Func(Of ModuleResult_Data_TVEpisode)
    End Interface

    Public Interface TVSeasonMetadataByConfirmedId
        Function PrepareConfirmedSeasonFetch(item As Database.DBElement, options As Structures.ScrapeOptions,
                                              cancellationPending As Func(Of Boolean)) As Func(Of ModuleResult_Data_TVSeason)
    End Interface

    Public Interface CancellableArtworkProvider
        Function ScrapeArtwork(ByRef item As Database.DBElement, ByRef images As MediaContainers.SearchResultsContainer,
                               modifiers As Structures.ScrapeModifiers, cancellationPending As Func(Of Boolean)) As ModuleResult
    End Interface

    Public Interface InteractiveTVSeasonMetadataProvider
        Function ScrapeTVSeasonWithIdentification(ByRef season As Database.DBElement, options As Structures.ScrapeOptions,
                                                   cancellationPending As Func(Of Boolean)) As ModuleResult_Data_TVSeason
    End Interface

    Public Interface CancellableMovieIdLookup
        Function GetTMDbIdByIMDbId(imdbId As String, ByRef tmdbId As Integer,
                                    cancellationPending As Func(Of Boolean)) As ModuleResult
    End Interface

    Public Interface MovieCollectionLookup
        ''' <param name="language">Language of the name</param>
        Function GetMovieCollection(imdbIdOrTmdbId As String, language As String, cancellationPending As Func(Of Boolean)) As MovieCollections.Answer
    End Interface

    Public Interface ScraperModule_Image_Movie

#Region "Events"

        Event ModuleSettingsChanged()
        Event ScraperEvent(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
        Event ScraperSetupChanged(ByVal name As String, ByVal State As Boolean, ByVal difforder As Integer)
        Event SetupNeedsRestart()
        Event ImagesDownloaded(ByVal Images As List(Of MediaContainers.Image))
        Event ProgressUpdated(ByVal iPercent As Integer)

#End Region 'Events

#Region "Properties"

        ReadOnly Property ModuleName() As String
        ReadOnly Property ModuleVersion() As String
        Property ScraperEnabled() As Boolean

#End Region 'Properties

#Region "Methods"

        Sub ScraperOrderChanged()
        Sub Init(ByVal sAssemblyName As String)
        Function InjectSetupScraper() As Containers.SettingsPanel
        Function QueryScraperCapabilities(ByVal cap As Enums.ModifierType) As Boolean
        Sub SaveSetupScraper(ByVal DoDispose As Boolean)
        Function Scraper(ByRef DBMovie As Database.DBElement, ByRef ImagesContainer As MediaContainers.SearchResultsContainer, ByVal ScrapeModifiers As Structures.ScrapeModifiers) As Interfaces.ModuleResult

#End Region 'Methods

    End Interface

    Public Interface ScraperModule_Image_MovieSet

#Region "Events"

        Event ModuleSettingsChanged()
        Event ScraperEvent(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
        Event ScraperSetupChanged(ByVal name As String, ByVal State As Boolean, ByVal difforder As Integer)
        Event SetupNeedsRestart()
        Event ImagesDownloaded(ByVal Posters As List(Of MediaContainers.Image))
        Event ProgressUpdated(ByVal iPercent As Integer)

#End Region 'Events

#Region "Properties"

        ReadOnly Property ModuleName() As String
        ReadOnly Property ModuleVersion() As String
        Property ScraperEnabled() As Boolean

#End Region 'Properties

#Region "Methods"

        Sub ScraperOrderChanged()
        Sub Init(ByVal sAssemblyName As String)
        Function InjectSetupScraper() As Containers.SettingsPanel
        Function QueryScraperCapabilities(ByVal cap As Enums.ModifierType) As Boolean
        Sub SaveSetupScraper(ByVal DoDispose As Boolean)
        Function Scraper(ByRef DBMovieSet As Database.DBElement, ByRef ImagesContainer As MediaContainers.SearchResultsContainer, ByVal ScrapeModifiers As Structures.ScrapeModifiers) As Interfaces.ModuleResult

#End Region 'Methods

    End Interface

    Public Interface ScraperModule_Image_TV

#Region "Events"

        Event ModuleSettingsChanged()
        Event ScraperEvent(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
        Event ScraperSetupChanged(ByVal name As String, ByVal State As Boolean, ByVal difforder As Integer)
        Event SetupNeedsRestart()
        Event ImagesDownloaded(ByVal Images As List(Of MediaContainers.Image))
        Event ProgressUpdated(ByVal iPercent As Integer)

#End Region 'Events

#Region "Properties"

        ReadOnly Property ModuleName() As String
        ReadOnly Property ModuleVersion() As String
        Property ScraperEnabled() As Boolean

#End Region 'Properties

#Region "Methods"

        Sub ScraperOrderChanged()
        Sub Init(ByVal sAssemblyName As String)
        Function InjectSetupScraper() As Containers.SettingsPanel
        Function QueryScraperCapabilities(ByVal cap As Enums.ModifierType) As Boolean
        Sub SaveSetupScraper(ByVal DoDispose As Boolean)
        Function Scraper(ByRef DBTV As Database.DBElement, ByRef ImagesContainer As MediaContainers.SearchResultsContainer, ByVal ScrapeModifiers As Structures.ScrapeModifiers) As Interfaces.ModuleResult

#End Region 'Methods

    End Interface

    Public Interface ScraperModule_Theme_Movie

#Region "Events"

        Event ModuleSettingsChanged()
        Event ScraperEvent(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
        Event ScraperSetupChanged(ByVal name As String, ByVal State As Boolean, ByVal difforder As Integer)
        Event SetupNeedsRestart()

#End Region 'Events

#Region "Properties"

        ReadOnly Property ModuleName() As String
        ReadOnly Property ModuleVersion() As String
        Property ScraperEnabled() As Boolean

#End Region 'Properties

#Region "Methods"

        Sub ScraperOrderChanged()
        Sub Init(ByVal sAssemblyName As String)
        Function InjectSetupScraper() As Containers.SettingsPanel
        Function Scraper(ByRef DBMovie As Database.DBElement, ByVal Type As Enums.ModifierType, ByRef ThemeList As List(Of MediaContainers.MediaFile)) As Interfaces.ModuleResult
        Sub SaveSetupScraper(ByVal DoDispose As Boolean)

#End Region 'Methods

    End Interface

    Public Interface ScraperModule_Theme_TV

#Region "Events"

        Event ModuleSettingsChanged()
        Event ScraperSetupChanged(ByVal name As String, ByVal State As Boolean, ByVal difforder As Integer)
        Event SetupNeedsRestart()
        Event ScraperEvent(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)

#End Region 'Events

#Region "Properties"

        ReadOnly Property ModuleName() As String
        ReadOnly Property ModuleVersion() As String
        Property ScraperEnabled() As Boolean

#End Region 'Properties

#Region "Methods"

        Sub ScraperOrderChanged()
        Sub Init(ByVal sAssemblyName As String)
        Function InjectSetupScraper() As Containers.SettingsPanel
        Function Scraper(ByRef DBTV As Database.DBElement, ByVal Type As Enums.ModifierType, ByRef ThemeList As List(Of MediaContainers.MediaFile)) As Interfaces.ModuleResult
        Sub SaveSetupScraper(ByVal DoDispose As Boolean)

#End Region 'Methods

    End Interface

    Public Interface CancellableThemeProvider
        Function ScrapeTheme(ByRef item As Database.DBElement, type As Enums.ModifierType,
                             ByRef themes As List(Of MediaContainers.MediaFile),
                             cancellationPending As Func(Of Boolean)) As ModuleResult
    End Interface

    Public Interface CancellableMovieTrailerProvider
        Function ScrapeMovieTrailers(ByRef movie As Database.DBElement, type As Enums.ModifierType,
                                     ByRef trailers As List(Of MediaContainers.MediaFile),
                                     cancellationPending As Func(Of Boolean)) As ModuleResult
    End Interface

    Public Interface ScraperModule_Trailer_Movie

#Region "Events"

        Event ModuleSettingsChanged()
        Event ScraperEvent(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
        Event ScraperSetupChanged(ByVal name As String, ByVal State As Boolean, ByVal difforder As Integer)
        Event SetupNeedsRestart()

#End Region 'Events

#Region "Properties"

        ReadOnly Property ModuleName() As String
        ReadOnly Property ModuleVersion() As String
        Property ScraperEnabled() As Boolean

#End Region 'Properties

#Region "Methods"

        Sub ScraperOrderChanged()
        Sub Init(ByVal sAssemblyName As String)
        Function InjectSetupScraper() As Containers.SettingsPanel
        Function Scraper(ByRef DBMovie As Database.DBElement, ByVal Type As Enums.ModifierType, ByRef TrailerList As List(Of MediaContainers.MediaFile)) As Interfaces.ModuleResult
        Sub SaveSetupScraper(ByVal DoDispose As Boolean)

#End Region 'Methods

    End Interface

#End Region 'Nested Interfaces

#Region "Nested Types"
    ''' <summary>
    ''' This structure is returned by most scraper interfaces to represent the
    ''' status of the operation that was requested
    ''' </summary>
    ''' <remarks></remarks>
    Public Structure ModuleResult

#Region "Fields"
        ''' <summary>
        ''' 
        ''' </summary>
        ''' <remarks></remarks>
        Public breakChain As Boolean
        ''' <summary>
        ''' An error has occurred in the module, and its operation has been cancelled. 
        ''' </summary>
        ''' <remarks></remarks>
        Public Cancelled As Boolean

#End Region 'Fields

    End Structure
    ''' <summary>
    ''' This structure is returned by movie data scraper interfaces to represent the
    ''' status of the operation that was requested
    ''' </summary>
    ''' <remarks></remarks>
    Public Structure ModuleResult_Data_Movie

#Region "Fields"
        ''' <summary>
        ''' 
        ''' </summary>
        ''' <remarks></remarks>
        Public breakChain As Boolean
        ''' <summary>
        ''' An error has occurred in the module, and its operation has been cancelled. 
        ''' </summary>
        ''' <remarks></remarks>
        Public Cancelled As Boolean

        Public RetrievalFailed As Boolean
        Public Result As MediaContainers.Movie

#End Region 'Fields

    End Structure
    ''' <summary>
    ''' This structure is returned by movieset data scraper interfaces to represent the
    ''' status of the operation that was requested
    ''' </summary>
    ''' <remarks></remarks>
    Public Structure ModuleResult_Data_MovieSet

#Region "Fields"
        ''' <summary>
        ''' 
        ''' </summary>
        ''' <remarks></remarks>
        Public breakChain As Boolean
        ''' <summary>
        ''' An error has occurred in the module, and its operation has been cancelled. 
        ''' </summary>
        ''' <remarks></remarks>
        Public Cancelled As Boolean

        Public Result As MediaContainers.Movieset

#End Region 'Fields

    End Structure
    ''' <summary>
    ''' This structure is returned by tv episode data scraper interfaces to represent the
    ''' status of the operation that was requested
    ''' </summary>
    ''' <remarks></remarks>
    Public Structure ModuleResult_Data_TVEpisode

#Region "Fields"
        ''' <summary>
        ''' 
        ''' </summary>
        ''' <remarks></remarks>
        Public breakChain As Boolean
        ''' <summary>
        ''' An error has occurred in the module, and its operation has been cancelled. 
        ''' </summary>
        ''' <remarks></remarks>
        Public Cancelled As Boolean

        Public RetrievalFailed As Boolean
        Public Result As MediaContainers.EpisodeDetails

#End Region 'Fields

    End Structure
    ''' <summary>
    ''' This structure is returned by tv season data scraper interfaces to represent the
    ''' status of the operation that was requested
    ''' </summary>
    ''' <remarks></remarks>
    Public Structure ModuleResult_Data_TVSeason

#Region "Fields"
        ''' <summary>
        ''' 
        ''' </summary>
        ''' <remarks></remarks>
        Public breakChain As Boolean
        ''' <summary>
        ''' An error has occurred in the module, and its operation has been cancelled. 
        ''' </summary>
        ''' <remarks></remarks>
        Public Cancelled As Boolean

        Public Result As MediaContainers.SeasonDetails
        Public ResolvedParentTMDbId As Integer

#End Region 'Fields

    End Structure
    ''' <summary>
    ''' This structure is returned by tv show data scraper interfaces to represent the
    ''' status of the operation that was requested
    ''' </summary>
    ''' <remarks></remarks>
    Public Structure ModuleResult_Data_TVShow

#Region "Fields"
        ''' <summary>
        ''' 
        ''' </summary>
        ''' <remarks></remarks>
        Public breakChain As Boolean
        ''' <summary>
        ''' An error has occurred in the module, and its operation has been cancelled. 
        ''' </summary>
        ''' <remarks></remarks>
        Public Cancelled As Boolean

        Public RetrievalFailed As Boolean
        Public Result As MediaContainers.TVShow
        Public CompleteSerial As Func(Of ModuleResult_Data_TVShow)
        Public CompleteCatalogSerial As Func(Of MediaContainers.UniqueidContainer, ModuleResult_Data_TVShow)

#End Region 'Fields

    End Structure

#End Region 'Nested Types

End Class
