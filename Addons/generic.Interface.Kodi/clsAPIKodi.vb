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
Imports generic.Interface.Kodi.KodiInterface
Imports NLog
Imports XBMCRPC
Imports System.Globalization
Imports System.IO
Imports System.Text.RegularExpressions
Imports System.Web

Namespace Kodi

    Public Class APIKodi

#Region "Fields"

        Shared logger As Logger = LogManager.GetCurrentClassLogger()
        'current selected host, Kodi Host type already declared in EmberAPI (XML serialization) -> no MySettings declaration needed here
        Private _currenthost As New Host
        'current selected client
        Private _kodi As Client
        'helper object, needed for communication client (notification, eventhandler support)
        Private platformServices As IPlatformServices = New PlatformServices
        'True: started by a save in Ember, False: started by the user
        Private ReadOnly _automatic As Boolean
        'hosts that did not answer, an automatic update does not wait for them again and again
        Private Shared ReadOnly _unreachable As New Dictionary(Of String, Date)
        'hosts whose home screen still shows the old details
        Private Shared ReadOnly _changedHosts As New Dictionary(Of String, Host)
        'hosts the user has already been told about
        Private Shared ReadOnly _announced As New HashSet(Of String)
        'hosts whose running scan the user has already been told about
        Private Shared ReadOnly _announcedScans As New HashSet(Of String)
        ''' <summary>
        ''' Addresses of the Kodis that reported a running scan for longer than the time limit
        ''' </summary>
        Private Shared ReadOnly _endlessScans As New HashSet(Of String)
        ''' <summary>
        ''' Time limits for a scan of one folder and of the whole library. A Kodi may report a running scan long after it finished.
        ''' </summary>
        Friend Shared ScanWaitCrossCheck As TimeSpan = TimeSpan.FromMinutes(1)
        Friend Shared ScanWaitItem As TimeSpan = TimeSpan.FromMinutes(5)
        Friend Shared ScanWaitLibrary As TimeSpan = TimeSpan.FromMinutes(60)
        Private Shared ReadOnly ScanWaitEndless As TimeSpan = TimeSpan.FromSeconds(5)
        Private Const PingTimeout As Integer = 6000
        ''' <summary>
        ''' How often a Kodi that does not answer is asked if it is scanning, before a scan and while waiting for the end of one
        ''' </summary>
        Private Const ScanStateTries As Integer = 3
        Private Const ScanWaitTries As Integer = 10
        Private Const ScanStateDelay As Integer = 1000
        Private Const RetryAfterSeconds As Integer = 60
        'Private NotificationsEnabled As Boolean


#End Region 'Fields

#Region "Events"

#End Region 'Events

#Region "Methods"
        ''' <summary>
        ''' Initialize Communication Client for ONE Kodi Host
        ''' </summary>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Public Sub New(ByVal host As KodiInterface.Host, Optional ByVal automatic As Boolean = False)
            _currenthost = host
            _automatic = automatic
            Init()
        End Sub
        ''' <summary>
        ''' Initialize API class (host)
        ''' </summary>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Friend Sub Init()
            'dispose old client before initalizing new ones (just to be safe) 
            If _kodi IsNot Nothing Then
                _kodi.Dispose()
            End If
            'now initialize new client object
            _kodi = New Client(platformServices, _currenthost.Address, _currenthost.Port, _currenthost.Username, _currenthost.Password)
            'Listen to Kodi Events
            'AddHandler _kodi.VideoLibrary.OnScanFinished, AddressOf VideoLibrary_OnScanFinished
            'AddHandler _kodi.VideoLibrary.OnCleanFinished, AddressOf VideoLibrary_OnCleanFinished
            '_kodi.StartNotificationListener()
        End Sub
        ''' <summary>
        ''' Get all movies from Kodi host
        ''' </summary>
        ''' <returns>list of kodi movies, Nothing: error</returns>
        ''' <remarks></remarks>
        Private Async Function GetAll_Movies() As Task(Of VideoLibrary.GetMoviesResponse)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetAllMovies: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                Dim response = Await _kodi.VideoLibrary.GetMovies(Video.Fields.Movie.AllFields).ConfigureAwait(False)
                Return response
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' 
        ''' </summary>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Private Async Function GetAll_MovieSets() As Task(Of VideoLibrary.GetMovieSetsResponse)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetAllMovieSets: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                Dim response = Await _kodi.VideoLibrary.GetMovieSets(Video.Fields.MovieSet.AllFields).ConfigureAwait(False)
                Return response
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function

        Private Async Function GetAll_TVEpisodes() As Task(Of VideoLibrary.GetEpisodesResponse)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetAllTVEpisodes: No host initialized! Abort!")
                Return Nothing
            End If

            Dim response_TVShows = Await GetAll_TVShows().ConfigureAwait(False)
            If response_TVShows IsNot Nothing AndAlso response_TVShows.tvshows IsNot Nothing AndAlso response_TVShows.tvshows.Count > 0 Then
                Dim lstTVEpisodes As New VideoLibrary.GetEpisodesResponse With {.episodes = New List(Of Video.Details.Episode)}
                For Each nTVShow In response_TVShows.tvshows
                    Dim response_TVEpisodes = Await GetAll_TVEpisodes(nTVShow.tvshowid)
                    If response_TVEpisodes IsNot Nothing AndAlso response_TVEpisodes.episodes.Count > 0 Then
                        lstTVEpisodes.episodes.AddRange(response_TVEpisodes.episodes)
                    End If
                Next
                Return lstTVEpisodes
            End If
            Return Nothing
        End Function

        Private Async Function GetAll_TVEpisodes(ByVal ShowID As Integer) As Task(Of VideoLibrary.GetEpisodesResponse)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetAllTVEpisodes: No host initialized! Abort!")
                Return Nothing
            End If

            Dim response_TVSeasons = Await GetAll_TVSeasons(ShowID).ConfigureAwait(False)
            If response_TVSeasons IsNot Nothing AndAlso response_TVSeasons.seasons IsNot Nothing AndAlso response_TVSeasons.seasons.Count > 0 Then
                Dim lstTVEpisodes As New VideoLibrary.GetEpisodesResponse With {.episodes = New List(Of Video.Details.Episode)}
                For Each nTVSeason In response_TVSeasons.seasons
                    Dim response_TVEpisodes = Await GetAll_TVEpisodes(ShowID, nTVSeason.season)
                    If response_TVEpisodes IsNot Nothing AndAlso response_TVEpisodes.episodes IsNot Nothing AndAlso response_TVEpisodes.episodes.Count > 0 Then
                        lstTVEpisodes.episodes.AddRange(response_TVEpisodes.episodes)
                    End If
                Next
                Return lstTVEpisodes
            End If
            Return Nothing
        End Function

        Private Async Function GetAll_TVEpisodes(ByVal ShowID As Integer, ByVal intSeason As Integer) As Task(Of VideoLibrary.GetEpisodesResponse)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetAllTVEpisodes: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                Dim response = Await _kodi.VideoLibrary.GetEpisodes(ShowID, intSeason, Video.Fields.Episode.AllFields).ConfigureAwait(False)
                Return response
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function

        Private Async Function GetAll_TVSeasons(ByVal ShowID As Integer) As Task(Of VideoLibrary.GetSeasonsResponse)
            If _kodi Is Nothing Then
                logger.Warn("[APIKodi] GetAllTVSeasons: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                Dim response = Await _kodi.VideoLibrary.GetSeasons(ShowID, Video.Fields.Season.AllFields).ConfigureAwait(False)
                Return response
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Get all tvshows from Kodi host
        ''' </summary>
        ''' <returns>list of kodi tv shows, Nothing: error</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' Notice: No exception handling here because this function is called/nested in other functions and an exception must not be consumed (meaning a disconnect host would not be recognized at once)
        ''' </remarks>
        Private Async Function GetAll_TVShows() As Task(Of VideoLibrary.GetTVShowsResponse)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetAllTVShows: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                Dim response = Await _kodi.VideoLibrary.GetTVShows(Video.Fields.TVShow.AllFields).ConfigureAwait(False)
                Return response
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Get full details of a Movie by ID
        ''' </summary>
        ''' <param name="iKodiID"></param>
        ''' <returns></returns>
        Private Async Function GetFullDetailsByID_Movie(ByVal iKodiID As Integer) As Task(Of Video.Details.Movie)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetFullDetailsByID_Movie: No host initialized! Abort!")
                Return Nothing
            End If

            If Not iKodiID = -1 Then
                Try
                    Dim KodiElement As VideoLibrary.GetMovieDetailsResponse = Await _kodi.VideoLibrary.GetMovieDetails(iKodiID, Video.Fields.Movie.AllFields).ConfigureAwait(False)
                    If KodiElement IsNot Nothing AndAlso KodiElement.moviedetails IsNot Nothing Then Return KodiElement.moviedetails
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name)
                    Return Nothing
                End Try
            End If
            Return Nothing
        End Function
        ''' <summary>
        ''' Get full details of a MovieSet by ID
        ''' </summary>
        ''' <param name="iKodiID"></param>
        ''' <returns></returns>
        Private Async Function GetFullDetailsByID_MovieSet(ByVal iKodiID As Integer) As Task(Of Video.Details.MovieSet)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetFullDetailsByID_MovieSet: No host initialized! Abort!")
                Return Nothing
            End If

            If Not iKodiID = -1 Then
                Try
                    Dim KodiElement As VideoLibrary.GetMovieSetDetailsResponse = Await _kodi.VideoLibrary.GetMovieSetDetails(iKodiID, Video.Fields.MovieSet.AllFields).ConfigureAwait(False)
                    If KodiElement IsNot Nothing AndAlso KodiElement.setdetails IsNot Nothing Then Return KodiElement.setdetails
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name)
                    Return Nothing
                End Try
            End If
            Return Nothing
        End Function
        ''' <summary>
        ''' Get full details of a MovieSet by ID
        ''' </summary>
        ''' <param name="iKodiID"></param>
        ''' <returns></returns>
        Private Async Function GetFullDetailsByID_TVEpisode(ByVal iKodiID As Integer) As Task(Of Video.Details.Episode)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetFullDetailsByID_TVEpisode: No host initialized! Abort!")
                Return Nothing
            End If

            If Not iKodiID = -1 Then
                Try
                    Dim KodiElement As VideoLibrary.GetEpisodeDetailsResponse = Await _kodi.VideoLibrary.GetEpisodeDetails(iKodiID, Video.Fields.Episode.AllFields).ConfigureAwait(False)
                    If KodiElement IsNot Nothing AndAlso KodiElement.episodedetails IsNot Nothing Then Return KodiElement.episodedetails
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name)
                    Return Nothing
                End Try
            End If
            Return Nothing
        End Function
        ''' <summary>
        ''' Get full details of a MovieSet by ID
        ''' </summary>
        ''' <param name="iKodiID"></param>
        ''' <returns></returns>
        Private Async Function GetFullDetailsByID_TVSeason(ByVal iKodiID As Integer) As Task(Of Video.Details.Season)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetFullDetailsByID_TVSeason: No host initialized! Abort!")
                Return Nothing
            End If

            If Not iKodiID = -1 Then
                Try
                    Dim KodiElement As VideoLibrary.GetSeasonDetailsResponse = Await _kodi.VideoLibrary.GetSeasonDetails(iKodiID, Video.Fields.Season.AllFields).ConfigureAwait(False)
                    If KodiElement IsNot Nothing AndAlso KodiElement.seasondetails IsNot Nothing Then Return KodiElement.seasondetails
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name)
                    Return Nothing
                End Try
            End If
            Return Nothing
        End Function
        ''' <summary>
        ''' Get full details of a MovieSet by ID
        ''' </summary>
        ''' <param name="iKodiID"></param>
        ''' <returns></returns>
        Private Async Function GetFullDetailsByID_TVShow(ByVal iKodiID As Integer) As Task(Of Video.Details.TVShow)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetFullDetailsByID_TVShow: No host initialized! Abort!")
                Return Nothing
            End If

            If Not iKodiID = -1 Then
                Try
                    Dim KodiElement As VideoLibrary.GetTVShowDetailsResponse = Await _kodi.VideoLibrary.GetTVShowDetails(iKodiID, Video.Fields.TVShow.AllFields).ConfigureAwait(False)
                    If KodiElement IsNot Nothing AndAlso KodiElement.tvshowdetails IsNot Nothing Then Return KodiElement.tvshowdetails
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name)
                    Return Nothing
                End Try
            End If
            Return Nothing
        End Function
        ''' <summary>
        ''' Get JSONRPC version of host
        ''' </summary>
        ''' <param name="kHost">specific host to query</param>
        ''' <remarks>
        ''' 2015/06/29 Cocotus - First implementation
        ''' </remarks>
        Public Shared Function GetHostJSONVersion(ByVal kHost As Host) As APIVersionInfo
            Try
                Dim _APIKodi As New APIKodi(kHost)
                Return _APIKodi.GetHostJSONVersion.Result
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Get JSON RPC version of host
        ''' </summary>
        ''' <returns>string which contains exact JSONRPC version, Nothing: Empty string</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Private Async Function GetHostJSONVersion() As Task(Of APIVersionInfo)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetHostJSONVersion: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                Dim response = Await _kodi.JSONRPC.Version.ConfigureAwait(False)
                Dim nAPIVersionInfo As New APIVersionInfo With {
                    .Codename = "unknown",
                    .Major = response.version.major,
                    .Minor = response.version.minor,
                    .Patch = response.version.patch}

                'see codename table here: http://kodi.wiki/view/JSON-RPC_API
                Select Case String.Concat(nAPIVersionInfo.Major.ToString, nAPIVersionInfo.Minor)
                    Case "20"
                        nAPIVersionInfo.Codename = "Dharma"
                    Case "40"
                        nAPIVersionInfo.Codename = "Eden"
                    Case "60"
                        nAPIVersionInfo.Codename = "Frodo"
                    Case "614"
                        nAPIVersionInfo.Codename = "Gotham"
                    Case "621"
                        nAPIVersionInfo.Codename = "Helix"
                    Case "625"
                        nAPIVersionInfo.Codename = "Isengard"
                    Case "632"
                        nAPIVersionInfo.Codename = "Jarvis"
                    Case "80"
                        nAPIVersionInfo.Codename = "Krypton"
                    Case Else
                        Select Case nAPIVersionInfo.Major.ToString
                            Case "8"
                                nAPIVersionInfo.Codename = "Krypton"
                            Case "10"
                                nAPIVersionInfo.Codename = "Leia"
                            Case "12"
                                nAPIVersionInfo.Codename = "Matrix"
                        End Select
                End Select
                Return nAPIVersionInfo
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Search movie ID in Kodi database
        ''' </summary>
        ''' <param name="tDBElement"></param>
        ''' <returns></returns>
        Private Async Function GetMediaID(ByVal tDBElement As Database.DBElement) As Task(Of Integer)
            Dim KodiID As Integer = -1

            Select Case tDBElement.ContentType
                Case Enums.ContentType.Movie
                    Dim KodiMovie As Video.Details.Movie = Await Search_Movie(tDBElement).ConfigureAwait(False)
                    If KodiMovie IsNot Nothing Then Return KodiMovie.movieid
                Case Enums.ContentType.MovieSet
                    Dim KodiMovieset As Video.Details.MovieSet = Await Search_MovieSet(tDBElement).ConfigureAwait(False)
                    If KodiMovieset IsNot Nothing Then Return KodiMovieset.setid
                Case Enums.ContentType.TVEpisode
                    Dim KodiEpsiode As Video.Details.Episode = Await Search_TVEpisode(tDBElement).ConfigureAwait(False)
                    If Not KodiEpsiode Is Nothing Then Return KodiEpsiode.episodeid
                Case Enums.ContentType.TVSeason
                    Dim KodiSeason As Video.Details.Season = Await Search_TVSeason(tDBElement).ConfigureAwait(False)
                    If Not KodiSeason Is Nothing Then Return KodiSeason.seasonid
                Case Enums.ContentType.TVShow
                    Dim KodiTVShow As Video.Details.TVShow = Await Search_TVShow(tDBElement).ConfigureAwait(False)
                    If Not KodiTVShow Is Nothing Then Return KodiTVShow.tvshowid
            End Select

            Return -1
        End Function
        ''' <summary>
        ''' Get movie playcount from Host
        ''' </summary>
        ''' <param name="mDBElement">Movie as DBElement</param>
        ''' <returns>true=Update successfull, false=error or movie not found in KodiDB</returns>
        ''' <remarks>
        ''' </remarks>
        Public Async Function GetPlaycount_AllMovies(ByVal GenericSubEvent As IProgress(Of GenericSubEventCallBackAsync), ByVal GenericMainEvent As IProgress(Of GenericEventCallBackAsync)) As Task(Of VideoLibrary.GetMoviesResponse)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetPlaycount_AllMovies: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                logger.Trace(String.Format("[APIKodi] [{0}] GetPlaycount_AllMovies | Start process...", _currenthost.Label))
                'get informations for all movies
                Return Await GetAll_Movies()

            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Get movie playcount from Host
        ''' </summary>
        ''' <param name="mDBElement">Movie as DBElement</param>
        ''' <returns>true=Update successfull, false=error or movie not found in KodiDB</returns>
        ''' <remarks>
        ''' </remarks>
        Public Async Function GetPlaycount_AllTVEpisodes(ByVal GenericSubEvent As IProgress(Of GenericSubEventCallBackAsync), ByVal GenericMainEvent As IProgress(Of GenericEventCallBackAsync)) As Task(Of VideoLibrary.GetEpisodesResponse)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetPlaycount_AllTVEpisodes: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                logger.Trace(String.Format("[APIKodi] [{0}] GetPlaycount_AllTVEpisodes | Start process...", _currenthost.Label))
                'get informations for all movies
                Return Await GetAll_TVEpisodes()

            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Get movie playcount from Host
        ''' </summary>
        ''' <param name="mDBElement">Movie as DBElement</param>
        ''' <returns>true=Update successfull, false=error or movie not found in KodiDB</returns>
        ''' <remarks>
        ''' </remarks>
        Public Async Function GetPlaycount_Movie(ByVal mDBElement As Database.DBElement, ByVal GenericSubEvent As IProgress(Of GenericSubEventCallBackAsync), ByVal GenericMainEvent As IProgress(Of GenericEventCallBackAsync)) As Task(Of WatchedState)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetPlaycount_Movie: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                logger.Trace(String.Format("[APIKodi] [{0}] GetPlaycount_Movie: ""{1}"" | Start process...", _currenthost.Label, mDBElement.Movie.Title))

                'search Movie ID in Kodi DB
                Dim KodiElement As Video.Details.Movie = Await GetFullDetailsByID_Movie(Await GetMediaID(mDBElement))

                If KodiElement IsNot Nothing Then
                    'check if we have to retrieve the PlayCount from Kodi
                    If Not mDBElement.Movie.PlayCount = KodiElement.playcount OrElse Not mDBElement.Movie.LastPlayed = KodiElement.lastplayed Then
                        Dim WatchedState As New WatchedState With {
                            .LastPlayed = KodiElement.lastplayed,
                            .PlayCount = KodiElement.playcount
                        }
                        logger.Trace(String.Format("[APIKodi] [{0}] GetPlaycount_Movie: ""{1}"" | Synced to Ember", _currenthost.Label, mDBElement.Movie.Title))
                        Return WatchedState
                    Else
                        logger.Trace(String.Format("[APIKodi] [{0}] GetPlaycount_Movie: ""{1}"" | Nothing to sync", _currenthost.Label, mDBElement.Movie.Title))
                        Return New WatchedState With {.AlreadyInSync = True}
                    End If
                Else
                    logger.Trace(String.Format("[APIKodi] [{0}] GetPlaycount_Movie: ""{1}"" | Nothing to sync (not found on host)", _currenthost.Label, mDBElement.Movie.Title))
                    Return Nothing
                End If

            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Get episode playcount from Host
        ''' </summary>
        ''' <param name="mDBElement">TVEpisode as DBElement</param>
        ''' <returns>true=Update successfull, false=error or episode not found in KodiDB</returns>
        ''' <remarks>
        ''' </remarks>
        Public Async Function GetPlaycount_TVEpisode(ByVal mDBElement As Database.DBElement, ByVal GenericSubEvent As IProgress(Of GenericSubEventCallBackAsync), ByVal GenericMainEvent As IProgress(Of GenericEventCallBackAsync)) As Task(Of WatchedState)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetPlaycount_TVEpisode: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                logger.Trace(String.Format("[APIKodi] [{0}] GetPlaycount_TVEpisode: ""{1}"" | Start syncing process...", _currenthost.Label, mDBElement.TVEpisode.Title))

                'search TV Episode ID in Kodi DB
                Dim KodiElement As Video.Details.Episode = Await GetFullDetailsByID_TVEpisode(Await GetMediaID(mDBElement))

                If KodiElement IsNot Nothing Then
                    'check if we have to retrieve the PlayCount from Kodi
                    If Not mDBElement.TVEpisode.Playcount = KodiElement.playcount OrElse Not mDBElement.TVEpisode.LastPlayed = KodiElement.lastplayed Then
                        Dim WatchedState As New WatchedState
                        WatchedState.PlayCount = KodiElement.playcount
                        WatchedState.LastPlayed = KodiElement.lastplayed
                        logger.Trace(String.Format("[APIKodi] [{0}] GetPlaycount_TVEpisode: ""{1}"" | Synced to Ember", _currenthost.Label, mDBElement.TVEpisode.Title))
                        Return WatchedState
                    Else
                        logger.Trace(String.Format("[APIKodi] [{0}] GetPlaycount_TVEpisode: ""{1}"" | Nothing to sync", _currenthost.Label, mDBElement.TVEpisode.Title))
                        Return New WatchedState With {.AlreadyInSync = True}
                    End If
                Else
                    logger.Trace(String.Format("[APIKodi] [{0}] GetPlaycount_TVEpisode: ""{1}"" | Nothing to sync (not found on host)", _currenthost.Label, mDBElement.TVEpisode.Title))
                    Return Nothing
                End If
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function

        Public Shared Function GetPathAndFilename(ByVal tDBElement As Database.DBElement, Optional ByVal tForcedContentType As Enums.ContentType = Enums.ContentType.None) As PathAndFilename
            Dim tPathAndFilename As New PathAndFilename With {.strFilename = String.Empty, .strPath = String.Empty}
            Dim tContentType As Enums.ContentType = If(tForcedContentType = Enums.ContentType.None, tDBElement.ContentType, tForcedContentType)

            Select Case tContentType
                Case Enums.ContentType.Movie, Enums.ContentType.TVEpisode
                    If FileUtils.Common.isVideoTS(tDBElement.Filename) Then
                        'Kodi needs the VIDEO_TS folder path
                        tPathAndFilename.strFilename = Path.GetFileName(tDBElement.Filename)
                        tPathAndFilename.strPath = Directory.GetParent(tDBElement.Filename).FullName
                    ElseIf FileUtils.Common.isBDRip(tDBElement.Filename) Then
                        'Kodi needs the BDMV folder path and index.bdmv as filename
                        Dim lFi As New List(Of FileInfo)
                        Dim di As DirectoryInfo = New DirectoryInfo(Directory.GetParent(Directory.GetParent(tDBElement.Filename).FullName).FullName)
                        lFi.AddRange(di.GetFiles)
                        For Each tFile In lFi
                            If tFile.Name.ToLower = "index.bdmv" Then
                                tPathAndFilename.strFilename = tFile.Name
                                Exit For
                            End If
                        Next
                        tPathAndFilename.strPath = Directory.GetParent(Directory.GetParent(tDBElement.Filename).FullName).FullName
                    Else
                        If FileUtils.Common.isStacked(tDBElement.Filename) OrElse
                            Path.GetExtension(tDBElement.Filename).ToLower = ".rar" OrElse
                            Path.GetExtension(tDBElement.Filename).ToLower = ".zip" Then
                            tPathAndFilename.bSpecialHandling = True
                            tPathAndFilename.strFilename = tDBElement.Filename
                            tPathAndFilename.strPath = Directory.GetParent(tDBElement.Filename).FullName
                        Else
                            tPathAndFilename.strFilename = Path.GetFileName(tDBElement.Filename)
                            tPathAndFilename.strPath = Directory.GetParent(tDBElement.Filename).FullName
                        End If
                    End If
                Case Enums.ContentType.TVShow
                    tPathAndFilename.strPath = tDBElement.ShowPath
            End Select

            If tPathAndFilename.strPath.Contains(Path.DirectorySeparatorChar) AndAlso Not tPathAndFilename.strPath.EndsWith(Path.DirectorySeparatorChar) Then
                tPathAndFilename.strPath = String.Concat(tPathAndFilename.strPath, Path.DirectorySeparatorChar)
            ElseIf tPathAndFilename.strPath.Contains(Path.AltDirectorySeparatorChar) AndAlso Not tPathAndFilename.strPath.EndsWith(Path.AltDirectorySeparatorChar) Then
                tPathAndFilename.strPath = String.Concat(tPathAndFilename.strPath, Path.AltDirectorySeparatorChar)
            End If

            Return tPathAndFilename
        End Function
        ''' <summary>
        ''' Replaces the folder of an Ember source with the folder that Kodi uses for it
        ''' </summary>
        ''' <returns>String.Empty if the path is not inside the local folder</returns>
        Friend Shared Function TranslatePath(ByVal strPath As String, ByVal strLocalFolder As String, ByVal strRemoteFolder As String) As String
            If String.IsNullOrEmpty(strPath) OrElse String.IsNullOrEmpty(strLocalFolder) OrElse String.IsNullOrEmpty(strRemoteFolder) Then Return String.Empty
            Dim separators = {Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar}
            Dim localFolder = strLocalFolder.Trim.TrimEnd(separators)
            'the separator distinguishes between "D:\Movies" and "D:\Movies Shared"
            If Not strPath.StartsWith(localFolder, StringComparison.OrdinalIgnoreCase) OrElse
                (strPath.Length > localFolder.Length AndAlso Not separators.Contains(strPath(localFolder.Length))) Then Return String.Empty

            Dim remoteSeparator = If(strRemoteFolder.Contains(Path.DirectorySeparatorChar), Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
            Dim relative = strPath.Substring(localFolder.Length).TrimStart(separators).Replace(Path.DirectorySeparatorChar, remoteSeparator).Replace(Path.AltDirectorySeparatorChar, remoteSeparator)
            Return String.Concat(strRemoteFolder.Trim.TrimEnd(separators), remoteSeparator, relative)
        End Function
        ''' <summary>
        ''' Selects the images that have to be changed in Kodi. Images that Ember does not know are kept.
        ''' </summary>
        ''' <param name="emberArt">Kodi path by image type. Nothing: Ember has no such image, String.Empty: the path is unknown to Kodi</param>
        ''' <param name="kodiArt">The images that Kodi uses now</param>
        ''' <param name="numberedFanart">Kodi path of fanart1, fanart2... on the disk. Nothing: unknown, leave them alone</param>
        ''' <returns>The images to set, and Nothing for the images to remove</returns>
        Friend Shared Function GetArtworkChanges(ByVal emberArt As Dictionary(Of String, String), ByVal kodiArt As Dictionary(Of String, String), Optional ByVal numberedFanart As Dictionary(Of String, String) = Nothing) As Dictionary(Of String, String)
            Dim changes As New Dictionary(Of String, String)
            Dim current = If(kodiArt, New Dictionary(Of String, String))
            Dim isRemovable = Function(type As String) current.ContainsKey(type) AndAlso Not IsOnlineImage(current(type))

            For Each image In emberArt
                If Not String.IsNullOrEmpty(image.Value) Then
                    changes(image.Key) = image.Value
                ElseIf image.Value Is Nothing AndAlso isRemovable(image.Key) Then
                    changes(image.Key) = Nothing
                End If
            Next
            If numberedFanart IsNot Nothing Then
                For Each image In numberedFanart.Where(Function(f) Not String.IsNullOrEmpty(f.Value))
                    changes(image.Key) = image.Value
                Next
                For Each type In current.Keys.Where(Function(f) Regex.IsMatch(f, "^fanart\d+$") AndAlso Not numberedFanart.ContainsKey(f) AndAlso isRemovable(f))
                    changes(type) = Nothing
                Next
            End If
            Return changes
        End Function
        ''' <summary>
        ''' Kodi has downloaded this image itself, it does not belong to the files that Ember manages
        ''' </summary>
        Private Shared Function IsOnlineImage(ByVal kodiPath As String) As Boolean
            Return Not String.IsNullOrEmpty(kodiPath) AndAlso Regex.IsMatch(Uri.UnescapeDataString(kodiPath), "^(image://)?https?://", RegexOptions.IgnoreCase)
        End Function
        ''' <summary>
        ''' Reads fanart1, fanart2... from the folder of a movie or TV show, as Kodi does
        ''' </summary>
        ''' <returns>Nothing if the folder can not be read</returns>
        Friend Function GetNumberedFanart(ByVal tDBElement As Database.DBElement) As Dictionary(Of String, String)
            Dim folder As String
            Dim prefix As String = String.Empty
            If tDBElement.ContentType = Enums.ContentType.TVShow Then
                folder = tDBElement.ShowPath
            Else
                If FileUtils.Common.isVideoTS(tDBElement.Filename) OrElse FileUtils.Common.isBDRip(tDBElement.Filename) OrElse FileUtils.Common.isStacked(tDBElement.Filename) Then Return Nothing
                folder = Path.GetDirectoryName(tDBElement.Filename)
                prefix = String.Concat("(", Regex.Escape(Path.GetFileNameWithoutExtension(tDBElement.Filename)), "-)?")
            End If
            Try
                Dim result As New Dictionary(Of String, String)
                'the longer name with the movie title is preferred
                For Each file In New DirectoryInfo(folder).GetFiles("*fanart*").OrderByDescending(Function(f) f.Name.Length)
                    Dim match = Regex.Match(file.Name, String.Concat("^", prefix, "(?<type>fanart\d+)\.(jpg|png)$"), RegexOptions.IgnoreCase)
                    Dim type = match.Groups("type").Value.ToLowerInvariant
                    If match.Success AndAlso Not result.ContainsKey(type) Then result.Add(type, GetRemotePath(file.FullName))
                Next
                Return result
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException
                logger.Warn(ex, String.Format("[APIKodi] [{0}] The numbered fanart in ""{1}"" is left alone", _currenthost.Label, folder))
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Unique IDs without empty entries. A second ID of the same type replaces the first one.
        ''' </summary>
        Friend Shared Function GetUniqueIDChanges(ByVal emberIDs As IEnumerable(Of KeyValuePair(Of String, String)), ByVal kodiIDs As Dictionary(Of String, String)) As Dictionary(Of String, String)
            Dim changes As New Dictionary(Of String, String)
            For Each id In emberIDs.Where(Function(f) Not String.IsNullOrEmpty(f.Key) AndAlso Not String.IsNullOrEmpty(f.Value))
                changes(id.Key) = id.Value
            Next
            'without an ID in Ember the IDs of Kodi are better than none
            If changes.Count > 0 AndAlso kodiIDs IsNot Nothing Then
                For Each id In kodiIDs.Where(Function(f) Not changes.ContainsKey(f.Key)).ToList
                    changes(id.Key) = Nothing
                Next
            End If
            Return changes
        End Function

        ''' <summary>
        ''' 
        ''' </summary>
        ''' <param name="LocalPath"></param>
        ''' <returns></returns>
        ''' <remarks>ATTENTION: It's not allowed to use "Remotepath.ToLower" (Kodi can't find UNC sources with wrong case)</remarks>
        Public Function GetRemotePath(ByVal strLocalPath As String) As String
            Dim strRemotePath As String = String.Empty

            'the longest source wins if one source is inside another one
            For Each Source In _currenthost.Sources.Where(Function(f) Not String.IsNullOrEmpty(f.LocalPath) AndAlso Not String.IsNullOrEmpty(f.RemotePath)).OrderByDescending(Function(f) f.LocalPath.Length)
                strRemotePath = TranslatePath(strLocalPath, Source.LocalPath, Source.RemotePath)
                If Not String.IsNullOrEmpty(strRemotePath) Then Exit For
            Next

            If String.IsNullOrEmpty(strRemotePath) Then logger.Error(String.Format("[APIKodi] [{0}] GetRemotePath: ""{1}"" | Source not mapped!", _currenthost.Label, strLocalPath))

            'Path encoding if needed
            If Regex.IsMatch(strRemotePath, "davs?:\/\/") OrElse
                Path.GetExtension(strRemotePath).ToLower = ".rar" OrElse
                Path.GetExtension(strRemotePath).ToLower = ".zip" Then
                'HttpUtility.UrlEncode does escape SPACE as + and not as %20, so we have to use Uri.EscapeDataString.
                'Uri.EscapeDataString use upper case for all escaped chars, Kodi use lower case. But it works, so it
                'looks like Kodi use .ToLower for comparing
                strRemotePath = Uri.EscapeDataString(strRemotePath)
            End If

            Return strRemotePath
        End Function
        ''' <summary>
        ''' Kodi rejects the whole item (-32602) if a list contains an empty text
        ''' </summary>
        Private Shared Function WithoutBlanks(ByVal values As List(Of String)) As List(Of String)
            Return values.Where(Function(value) Not String.IsNullOrWhiteSpace(value)).ToList()
        End Function
        ''' <summary>
        ''' 
        ''' </summary>
        ''' <param name="LocalPath"></param>
        ''' <returns></returns>
        ''' <remarks>ATTENTION: It's not allowed to use "Remotepath.ToLower" (Kodi can't find UNC sources with wrong case)</remarks>
        Private Function GetRemotePath_MovieSet(ByVal strLocalPath As String) As String
            If String.IsNullOrEmpty(_currenthost.MovieSetArtworksPath) Then
                logger.Error(String.Format("[APIKodi] [{0}] [GetRemotePath_MovieSet]: No MovieSet Artwork path definied for this host!", _currenthost.Label))
                Return Nothing
            End If

            Dim RemotePath As String = String.Empty

            For Each Source In Master.eSettings.GetMovieSetsArtworkPaths().OrderByDescending(Function(f) f.Length)
                RemotePath = TranslatePath(strLocalPath, Source, _currenthost.MovieSetArtworksPath)
                If Not String.IsNullOrEmpty(RemotePath) Then Exit For
            Next

            Return RemotePath
        End Function
        ''' <summary>
        ''' Get all video sources configured in host
        ''' </summary>
        ''' <param name="kHost">specific host to query</param>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' Called from dlgHost.vb when user hits "Populate" button to get host sources
        ''' </remarks>
        Public Shared Function GetSources(ByVal kHost As KodiInterface.Host) As List(Of List.Items.SourcesItem)
            Try
                Dim _APIKodi As New Kodi.APIKodi(kHost)
                Return _APIKodi.GetSources(Files.Media.video).Result
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Finds the Kodi folder that belongs to each Ember source by comparing the names of the folders inside
        ''' </summary>
        ''' <param name="localSources">Paths of the Ember sources</param>
        ''' <param name="kodiSources">Paths of the Kodi sources</param>
        ''' <returns>Kodi path by Ember source, only for sources that have been recognized</returns>
        Public Shared Function MatchSources(ByVal kHost As Host, ByVal localSources As IEnumerable(Of String), ByVal kodiSources As IEnumerable(Of String)) As Dictionary(Of String, String)
            Dim _APIKodi As New APIKodi(kHost)
            Return MatchSources(localSources, kodiSources, Function(f) Task.Run(Function() _APIKodi.GetFolderNames(f)).Result)
        End Function

        Friend Shared Function MatchSources(ByVal localSources As IEnumerable(Of String), ByVal kodiSources As IEnumerable(Of String), ByVal getRemoteNames As Func(Of String, HashSet(Of String))) As Dictionary(Of String, String)
            Const MaxDepth As Integer = 3
            Dim result As New Dictionary(Of String, String)
            Dim cache As New Dictionary(Of String, HashSet(Of String))
            Dim readRemote = Function(folder As String) As HashSet(Of String)
                                 Dim names As HashSet(Of String) = Nothing
                                 If Not cache.TryGetValue(folder, names) Then
                                     names = getRemoteNames(folder)
                                     cache.Add(folder, names)
                                 End If
                                 Return names
                             End Function

            For Each localSource In localSources
                Dim localNames As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
                Try
                    'files are compared too, some sources have no folders
                    localNames.UnionWith(New DirectoryInfo(localSource).EnumerateFileSystemInfos().Take(500).Select(Function(f) f.Name))
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException
                    logger.Warn(ex, String.Format("[APIKodi] MatchSources: ""{0}"" can not be read", localSource))
                End Try
                If localNames.Count = 0 Then Continue For

                Dim segments = localSource.Split({Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar}, StringSplitOptions.RemoveEmptyEntries)
                Dim bestScore As Double = 0
                For Each kodiSource In kodiSources
                    Dim separator = If(kodiSource.Contains(Path.DirectorySeparatorChar), Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)
                    Dim root = String.Concat(kodiSource.TrimEnd(separator), separator)
                    'the Ember source can be the Kodi source itself or a folder inside
                    For depth = 0 To Math.Min(MaxDepth, segments.Length - 1)
                        Dim candidate = root
                        For Each segment In segments.Skip(segments.Length - depth)
                            Dim parentNames = readRemote(candidate)
                            Dim name = If(parentNames Is Nothing, Nothing, parentNames.FirstOrDefault(Function(f) f.Equals(segment, StringComparison.OrdinalIgnoreCase)))
                            candidate = If(name Is Nothing, Nothing, String.Concat(candidate, name, separator))
                            If candidate Is Nothing Then Exit For
                        Next
                        If candidate Is Nothing Then Continue For
                        Dim remoteNames = readRemote(candidate)
                        If remoteNames Is Nothing OrElse remoteNames.Count = 0 Then Continue For
                        'Kodi hides some files, so the score counts how many of its names exist in Ember's folder, and how many of the folder it covers
                        Dim common = remoteNames.Where(Function(f) localNames.Contains(f)).Count
                        Dim score = common / Math.Max(1, Math.Min(remoteNames.Count, localNames.Count))
                        If score >= 0.5 AndAlso score > bestScore Then
                            bestScore = score
                            result(localSource) = candidate
                        End If
                    Next
                Next
            Next
            Return result
        End Function

        Private Async Function GetFolderNames(ByVal folder As String) As Task(Of HashSet(Of String))
            Try
                Dim response = Await _kodi.Files.GetDirectory(folder, Files.Media.files).ConfigureAwait(False)
                Dim separators = {Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar}
                Return New HashSet(Of String)(If(response?.files Is Nothing, Enumerable.Empty(Of String), response.files.Select(Function(f) f.file.TrimEnd(separators).Split(separators).Last)))
            Catch ex As Exception
                logger.Trace(String.Format("[APIKodi] [{0}] GetFolderNames: ""{1}"" | {2}", _currenthost.Label, folder, ex.Message))
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Reads Kodi's "Movie set information folder"
        ''' </summary>
        ''' <returns>String.Empty if it is not set</returns>
        Public Shared Function GetMovieSetFolder(ByVal kHost As Host) As String
            Try
                Dim _APIKodi As New APIKodi(kHost)
                Dim response = Task.Run(Function() _APIKodi._kodi.Settings.GetSettingValue("videolibrary.moviesetsfolder")).Result
                Return If(response?.value Is Nothing, String.Empty, response.value.ToString)
            Catch ex As Exception
                logger.Warn(ex, String.Format("[APIKodi] [{0}] GetMovieSetFolder", kHost.Label))
                Return String.Empty
            End Try
        End Function
        ''' <summary>
        ''' Get all sources configured in Kodi host
        ''' </summary>
        ''' <param name="mediaType">type of source (default: video)</param>
        ''' <returns>list of sources</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' 2015/07/05 Cocotus - Added multipath support, i.e nfs://192.168.2.200/Media_1/Movie/nfs://192.168.2.200/Media_2/Movie/
        ''' </remarks>
        Private Async Function GetSources(mediaType As Files.Media) As Task(Of List(Of List.Items.SourcesItem))
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] [GetSources] No host initialized! Abort!")
                Return Nothing
            End If

            Try
                Dim response = Await _kodi.Files.GetSources(mediaType).ConfigureAwait(False)
                If response Is Nothing OrElse response.sources Is Nothing Then
                    Return Nothing
                Else
                    Dim tmplist = response.sources.ToList

                    'type multipath sources contain multiple paths
                    Dim lstremotesources As New List(Of List.Items.SourcesItem)
                    Dim paths As New List(Of String)
                    Const MultiPath As String = "multipath://"
                    For Each remotesource In tmplist
                        Dim newsource As New List.Items.SourcesItem
                        If remotesource.file.StartsWith(MultiPath) Then
                            logger.Trace(String.Format("[APIKodi] [{0}] [GetSources] Multipath format, try to split: {1}", _currenthost.Label, remotesource.file))
                            'remove "multipath://" from path and split on "/"
                            'i.e multipath://nfs%3a%2f%2f192.168.2.200%2fMedia_1%2fMovie%2f/nfs%3a%2f%2f192.168.2.200%2fMedia_2%2fMovie%2f/
                            For Each path As String In remotesource.file.Remove(0, MultiPath.Length).Split("/"c)
                                If Not String.IsNullOrEmpty(path) Then
                                    newsource = New List.Items.SourcesItem
                                    'URL decode each item
                                    newsource.file = Web.HttpUtility.UrlDecode(path)
                                    newsource.label = remotesource.label
                                    lstremotesources.Add(newsource)
                                    logger.Trace(String.Format("[APIKodi] [{0}] [GetSources] Added Source: {1}", _currenthost.Label, newsource.file))
                                End If
                            Next
                        Else
                            newsource.file = remotesource.file
                            newsource.label = remotesource.label
                            lstremotesources.Add(newsource)
                            logger.Trace(String.Format("[APIKodi] [{0}] [GetSources] Added Source: {1}", _currenthost.Label, remotesource.file))
                        End If
                    Next

                    Return lstremotesources
                End If
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function

        Private Async Function GetTextures(ByVal tDBElement As Database.DBElement) As Task(Of Textures.GetTexturesResponse)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] [GetTextures] No host initialized! Abort!")
                Return Nothing
            End If

            Dim lImagesToRemove As New List(Of String)

            With tDBElement.ImagesContainer
                If .Banner.LocalFilePathSpecified Then lImagesToRemove.Add(.Banner.LocalFilePath)
                If .CharacterArt.LocalFilePathSpecified Then lImagesToRemove.Add(.CharacterArt.LocalFilePath)
                If .ClearArt.LocalFilePathSpecified Then lImagesToRemove.Add(.ClearArt.LocalFilePath)
                If .ClearLogo.LocalFilePathSpecified Then lImagesToRemove.Add(.ClearLogo.LocalFilePath)
                If .DiscArt.LocalFilePathSpecified Then lImagesToRemove.Add(.DiscArt.LocalFilePath)
                If .Fanart.LocalFilePathSpecified Then lImagesToRemove.Add(.Fanart.LocalFilePath)
                If .Keyart.LocalFilePathSpecified Then lImagesToRemove.Add(.Keyart.LocalFilePath)
                If .Landscape.LocalFilePathSpecified Then lImagesToRemove.Add(.Landscape.LocalFilePath)
                If .Poster.LocalFilePathSpecified Then lImagesToRemove.Add(.Poster.LocalFilePath)
            End With

            Select Case tDBElement.ContentType
                Case Enums.ContentType.Movie
                    For Each tActor As MediaContainers.Person In tDBElement.Movie.Actors.Where(Function(f) f.LocalFilePathSpecified)
                        lImagesToRemove.Add(tActor.LocalFilePath)
                    Next
                Case Enums.ContentType.TVEpisode
                    For Each tActor As MediaContainers.Person In tDBElement.TVEpisode.Actors.Where(Function(f) f.LocalFilePathSpecified)
                        lImagesToRemove.Add(tActor.LocalFilePath)
                    Next
                Case Enums.ContentType.TVShow
                    For Each tActor As MediaContainers.Person In tDBElement.TVShow.Actors.Where(Function(f) f.LocalFilePathSpecified)
                        lImagesToRemove.Add(tActor.LocalFilePath)
                    Next
            End Select

            If lImagesToRemove.Count > 0 Then
                Try
                    Dim filter As New List.Filter.TexturesOr With {.or = New List(Of Object)}
                    For Each tURL As String In lImagesToRemove
                        Dim filterRule As New List.Filter.Rule.Textures
                        filterRule.field = List.Filter.Fields.Textures.url
                        filterRule.Operator = List.Filter.Operators.Is
                        filterRule.value = If(tDBElement.ContentType = Enums.ContentType.MovieSet, GetRemotePath_MovieSet(tURL), GetRemotePath(tURL))
                        filter.or.Add(filterRule)
                    Next

                    'TODO: JSON is limited to 20k characters. We have to split the filter if there are to many actor thumbs
                    Dim response As Textures.GetTexturesResponse = Await _kodi.Textures.GetTextures(filter, Textures.Fields.Texture.AllFields)
                    Return response
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name)
                    Return Nothing
                End Try
            End If
            Return Nothing
        End Function

        Private Async Function FindMovies(ByVal folder As String, ByVal nameOperator As List.Filter.Operators, ByVal name As String) As Task(Of VideoLibrary.GetMoviesResponse)
            Dim filter As New List.Filter.MoviesAnd With {.and = New List(Of Object)}
            filter.and.Add(New List.Filter.Rule.Movies With {
                           .field = List.Filter.Fields.Movies.path,
                           .Operator = List.Filter.Operators.Is,
                           .value = folder
                           })
            filter.and.Add(New List.Filter.Rule.Movies With {
                           .field = List.Filter.Fields.Movies.filename,
                           .Operator = nameOperator,
                           .value = name
                           })
            Return Await _kodi.VideoLibrary.GetMovies(filter:=filter).ConfigureAwait(False)
        End Function
        ''' <summary>
        ''' A movie in several files has one name in Kodi: "stack://file1 , file2". A comma that belongs to a file is doubled.
        ''' </summary>
        Private Function GetNameInStack(ByVal strLocalPath As String) As String
            Return GetRemotePath(strLocalPath).Replace(",", ",,")
        End Function
        ''' <returns>File names without their folder, Nothing if it is not a movie in several files</returns>
        Friend Shared Function GetStackedFiles(ByVal strKodiFile As String) As List(Of String)
            Const prefix As String = "stack://"
            If String.IsNullOrEmpty(strKodiFile) OrElse Not strKodiFile.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) Then Return Nothing
            Return strKodiFile.Substring(prefix.Length).Split({" , "}, StringSplitOptions.RemoveEmptyEntries).
                Select(Function(f) f.Replace(",,", ",").Split("/"c, "\"c).Last).ToList
        End Function

        ''' <summary>
        ''' The files that Kodi has joined into one movie, Nothing if the last movie was not joined
        ''' </summary>
        Private _joinedFiles As List(Of String)

        Private Async Function Search_Movie(ByVal tDBElement As Database.DBElement) As Task(Of Video.Details.Movie)
            _joinedFiles = Nothing
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] [SearchMovie] No host initialized! Abort!")
                Return Nothing
            End If

            Dim kMovies As VideoLibrary.GetMoviesResponse

            Dim tPathAndFilename As PathAndFilename = GetPathAndFilename(tDBElement)
            Dim strRemotePath As String = GetRemotePath(tPathAndFilename.strPath)

            If Not String.IsNullOrEmpty(strRemotePath) Then
                Try
                    If Not tPathAndFilename.bSpecialHandling Then
                        kMovies = Await FindMovies(strRemotePath, List.Filter.Operators.Is, tPathAndFilename.strFilename).ConfigureAwait(False)
                        If If(kMovies?.movies?.Count, 0) = 0 AndAlso Not FileUtils.Common.isVideoTS(tDBElement.Filename) AndAlso Not FileUtils.Common.isBDRip(tDBElement.Filename) Then
                            Dim joined = Await FindMovies(strRemotePath, List.Filter.Operators.contains, GetNameInStack(tDBElement.Filename)).ConfigureAwait(False)
                            If If(joined?.movies?.Count, 0) = 1 Then
                                _joinedFiles = GetStackedFiles((Await GetFullDetailsByID_Movie(joined.movies(0).movieid).ConfigureAwait(False))?.file)
                                If _joinedFiles IsNot Nothing Then logger.Warn(String.Format("[APIKodi] [{0}] [SearchMovie] ""{1}"" | Joined by Kodi: {2}", _currenthost.Label, tDBElement.Filename, String.Join(" | ", _joinedFiles)))
                            End If
                        End If
                    ElseIf FileUtils.Common.isStacked(tDBElement.Filename) Then
                        kMovies = Await FindMovies(strRemotePath, List.Filter.Operators.contains, GetNameInStack(tDBElement.Filename)).ConfigureAwait(False)
                        'the only part of a movie is a normal file for Kodi
                        If If(kMovies?.movies?.Count, 0) = 0 Then kMovies = Await FindMovies(strRemotePath, List.Filter.Operators.Is, Path.GetFileName(tDBElement.Filename)).ConfigureAwait(False)
                    Else
                        kMovies = Await FindMovies(strRemotePath, List.Filter.Operators.contains, GetRemotePath(tPathAndFilename.strFilename)).ConfigureAwait(False)
                    End If
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name)
                    Return Nothing
                End Try
            Else
                logger.Error(String.Format("[APIKodi] [{0}] [SearchMovie] ""{1}"" | Source not mapped!", _currenthost.Label, tDBElement.Source.Path))
                Fail(ReasonNotMapped(tDBElement))
                Return Nothing
            End If

            If kMovies IsNot Nothing Then
                If kMovies.movies IsNot Nothing Then
                    If kMovies.movies.Count = 1 Then
                        logger.Trace(String.Format("[APIKodi] [{0}] [SearchMovie] ""{1}"" | OK, found in host database! [ID:{2}]", _currenthost.Label, tDBElement.Filename, kMovies.movies.Item(0).movieid))
                        Return kMovies.movies.Item(0)
                    ElseIf kMovies.movies.Count > 1 Then
                        logger.Warn(String.Format("[APIKodi] [{0}] [SearchMovie] ""{1}"" | MORE THAN ONE movie found in host database!", _currenthost.Label, tDBElement.Filename))
                        Fail(ReasonDuplicate())
                        Return Nothing
                    Else
                        logger.Warn(String.Format("[APIKodi] [{0}] [SearchMovie] ""{1}"" | NOT found in host database!", _currenthost.Label, tDBElement.Filename))
                        _isAbsent = True
                        Return Nothing
                    End If
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] [SearchMovie] ""{1}"" | NOT found in host database!", _currenthost.Label, tDBElement.Filename))
                    _isAbsent = True
                    Return Nothing
                End If
            Else
                logger.Error(String.Format("[APIKodi] [{0}] [SearchMovie] ""{1}"" | No connection to Host!", _currenthost.Label, tDBElement.Filename))
                Return Nothing
            End If
        End Function

        Private Async Function Search_MovieSet(ByVal tDBElement As Database.DBElement) As Task(Of Video.Details.MovieSet)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] SearchMovieSet: No host initialized! Abort!")
                Return Nothing
            End If

            'get a list of all moviesets saved in Kodi DB
            Dim kMovieSets As VideoLibrary.GetMovieSetsResponse = Await GetAll_MovieSets().ConfigureAwait(False)

            If kMovieSets IsNot Nothing Then
                If kMovieSets.sets IsNot Nothing Then

                    'compare by movieset title
                    For Each tMovieSet In kMovieSets.sets
                        If tMovieSet.title.ToLower = tDBElement.MovieSet.Title.ToLower Then
                            logger.Trace(String.Format("[APIKodi] [{0}] SearchMovieSetByDetails: ""{1}"" | OK, found in host database! [ID:{2}]", _currenthost.Label, tDBElement.MovieSet.Title, tMovieSet.setid))
                            Return tMovieSet
                        End If
                    Next

                    'compare by movies inside movieset
                    For Each tMovie In tDBElement.MoviesInSet
                        logger.Trace(String.Format("[APIKodi] [{0}] SearchMovieSetByDetails: ""{1}"" | NOT found in database, trying to find the movieset by movies...", _currenthost.Label, tDBElement.MovieSet.Title))
                        'search movie ID in Kodi DB
                        Dim MovieID As Integer = -1
                        Dim KodiMovie = Await Search_Movie(tMovie.DBMovie).ConfigureAwait(False)
                        If KodiMovie IsNot Nothing Then
                            For Each tMovieSet In kMovieSets.sets
                                If tMovieSet.setid = KodiMovie.setid Then
                                    logger.Trace(String.Format("[APIKodi] [{0}] SearchMovieSetByDetails: ""{1}"" | OK, found in host database by movie ""{2}""! [ID:{3}]", _currenthost.Label, tDBElement.MovieSet.Title, KodiMovie.title, tMovieSet.setid))
                                    Return tMovieSet
                                End If
                            Next
                        End If
                    Next

                    logger.Warn(String.Format("[APIKodi] [{0}] SearchMovieSetByDetails: ""{1}"" | NOT found in host database!", _currenthost.Label, tDBElement.MovieSet.Title))
                    Return Nothing
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] SearchMovieSetByDetails: ""{1}"" | NOT found in host database!", _currenthost.Label, tDBElement.MovieSet.Title))
                    Return Nothing
                End If
            Else
                logger.Error(String.Format("[APIKodi] [{0}] SearchMovieSetByDetails: ""{1}"" | No connection to Host!", _currenthost.Label, tDBElement.MovieSet.Title))
                Return Nothing
            End If
        End Function

        Private Async Function Search_TVEpisode(ByVal tDBElement As Database.DBElement) As Task(Of Video.Details.Episode)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] SearchTVEpisode: No host initialized! Abort!")
                Return Nothing
            End If

            Dim kTVEpisodes As VideoLibrary.GetEpisodesResponse

            Dim tPathAndFilename As PathAndFilename = GetPathAndFilename(tDBElement)
            Dim strFilename As String = If(tPathAndFilename.bSpecialHandling, GetRemotePath(tPathAndFilename.strFilename), tPathAndFilename.strFilename)
            Dim strRemotePath As String = GetRemotePath(tPathAndFilename.strPath)

            If Not String.IsNullOrEmpty(strRemotePath) Then
                Try
                    Dim filter As New List.Filter.EpisodesAnd With {.and = New List(Of Object)}
                    Dim filterRule_Path As New List.Filter.Rule.Episodes With {
                        .field = List.Filter.Fields.Episodes.path,
                        .Operator = List.Filter.Operators.Is,
                        .value = strRemotePath
                    }
                    filter.and.Add(filterRule_Path)
                    Dim filterRule_Filename As New List.Filter.Rule.Episodes With {
                        .field = List.Filter.Fields.Episodes.filename,
                        .Operator = List.Filter.Operators.Is,
                        .value = Path.GetFileName(strFilename)
                    }
                    filter.and.Add(filterRule_Filename)

                    'Kodi only sends the numbers if they are asked for, they are needed for a file with several episodes
                    kTVEpisodes = Await _kodi.VideoLibrary.GetEpisodes(properties:=New Video.Fields.Episode From {Video.Fields.EpisodeItem.season, Video.Fields.EpisodeItem.episode}, filter:=filter).ConfigureAwait(False)
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name)
                    Return Nothing
                End Try
            Else
                logger.Error(String.Format("[APIKodi] [{0}] SearchTVEpisode: ""{1}"" | Source not mapped!", _currenthost.Label, tDBElement.Source.Path))
                Fail(ReasonNotMapped(tDBElement))
                Return Nothing
            End If

            If kTVEpisodes IsNot Nothing Then
                If kTVEpisodes.episodes IsNot Nothing Then
                    If kTVEpisodes.episodes.Count = 1 AndAlso IsOtherPart(tDBElement, kTVEpisodes.episodes(0).season, kTVEpisodes.episodes(0).episode) Then
                        logger.Warn(String.Format("[APIKodi] [{0}] SearchTVEpisode: ""{1}"" | Kodi only has another episode of this file", _currenthost.Label, tDBElement.Filename))
                        _isAbsent = True
                        Return Nothing
                    ElseIf kTVEpisodes.episodes.Count = 1 Then
                        logger.Trace(String.Format("[APIKodi] [{0}] SearchTVEpisode: ""{1}"" | OK, found in host database! [ID:{2}]", _currenthost.Label, tDBElement.Filename, kTVEpisodes.episodes.Item(0).episodeid))
                        Return kTVEpisodes.episodes.Item(0)
                    ElseIf kTVEpisodes.episodes.Count > 1 Then
                        'try to filter MultiEpisode files
                        Dim sEpisode = kTVEpisodes.episodes.Where(Function(f) f.season = tDBElement.TVEpisode.Season AndAlso f.episode = tDBElement.TVEpisode.Episode)
                        If sEpisode.Count = 1 Then
                            Return sEpisode(0)
                        ElseIf sEpisode.Count > 1 Then
                            logger.Warn(String.Format("[APIKodi] [{0}] SearchTVEpisode: ""{1}"" | MORE THAN ONE episode found in host database!", _currenthost.Label, tDBElement.Filename))
                            Fail(ReasonDuplicate())
                            Return Nothing
                        Else
                            logger.Warn(String.Format("[APIKodi] [{0}] SearchTVEpisode: ""{1}"" | NOT found in host database!", _currenthost.Label, tDBElement.Filename))
                            _isAbsent = True
                            Return Nothing
                        End If
                    Else
                        logger.Warn(String.Format("[APIKodi] [{0}] SearchTVEpisode: ""{1}"" | NOT found in host database!", _currenthost.Label, tDBElement.Filename))
                        _isAbsent = True
                        Return Nothing
                    End If
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] SearchTVEpisode: ""{1}"" | NOT found in host database!", _currenthost.Label, tDBElement.Filename))
                    _isAbsent = True
                    Return Nothing
                End If
            Else
                logger.Error(String.Format("[APIKodi] [{0}] SearchTVEpisode: ""{1}"" | No connection to Host!", _currenthost.Label, tDBElement.Filename))
                Return Nothing
            End If
        End Function

        ''' <summary>
        ''' The other episodes of the same video file in the database of Ember
        ''' </summary>
        Private Shared Function GetOtherParts(ByVal dbElement As Database.DBElement) As IEnumerable(Of Database.DBElement)
            If Not dbElement.FilenameIDSpecified Then Return Enumerable.Empty(Of Database.DBElement)
            Return Master.DB.LoadAll_TVEpisodes_ByFileId(dbElement.FilenameID, False).Where(Function(f) Not f.ID = dbElement.ID)
        End Function

        ''' <summary>
        ''' True if the numbers of Kodi do not belong to this episode, but to another one of the same video file
        ''' </summary>
        Private Shared Function IsOtherPart(ByVal dbElement As Database.DBElement, ByVal season As Integer, ByVal episode As Integer) As Boolean
            If dbElement.TVEpisode.Season = season AndAlso dbElement.TVEpisode.Episode = episode Then Return False
            Return GetOtherParts(dbElement).Any(Function(f) f.TVEpisode.Season = season AndAlso f.TVEpisode.Episode = episode)
        End Function

        Private Async Function Search_TVSeason(ByVal tDBElement As Database.DBElement) As Task(Of Video.Details.Season)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] SearchTVSeason: No host initialized! Abort!")
                Return Nothing
            End If

            Dim KodiTVShow = Await Search_TVShow(tDBElement).ConfigureAwait(False)
            Dim ShowID As Integer = -1
            If KodiTVShow IsNot Nothing Then
                ShowID = KodiTVShow.tvshowid
            End If
            If ShowID = -1 Then
                logger.Warn(String.Format("[APIKodi] [{0}] SearchTVSeason: ""{1}: Season {2}"" | NOT found in host database!", _currenthost.Label, tDBElement.ShowPath, tDBElement.TVSeason.Season))
                Return Nothing
            End If

            'get a list of all seasons saved in Kodi DB by ShowID
            Dim kTVSeasons As VideoLibrary.GetSeasonsResponse = Await GetAll_TVSeasons(ShowID).ConfigureAwait(False)

            If kTVSeasons IsNot Nothing Then
                If kTVSeasons.seasons IsNot Nothing Then
                    Dim result = kTVSeasons.seasons.FirstOrDefault(Function(f) f.season = tDBElement.TVSeason.Season)
                    If result IsNot Nothing Then
                        logger.Trace(String.Format("[APIKodi] [{0}] SearchTVSeason: ""{1}: Season {2}"" | OK, found in host database! [ID:{3}]", _currenthost.Label, tDBElement.ShowPath, tDBElement.TVSeason.Season, result.seasonid))
                        Return result
                    Else
                        logger.Warn(String.Format("[APIKodi] [{0}] SearchTVSeason: ""{1}: Season {2}"" | NOT found in host database!", _currenthost.Label, tDBElement.ShowPath, tDBElement.TVSeason.Season))
                        Return Nothing
                    End If
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] SearchTVSeason: ""{1}: Season {2}"" | NOT found in host database!", _currenthost.Label, tDBElement.ShowPath, tDBElement.TVSeason.Season))
                    Return Nothing
                End If
            Else
                logger.Error(String.Format("[APIKodi] [{0}] SearchTVSeason: ""{1}: Season {2}"" | No connection to Host!", _currenthost.Label, tDBElement.ShowPath, tDBElement.TVSeason.Season))
                Return Nothing
            End If
        End Function

        Private Async Function Search_TVShow(ByVal tDBElement As Database.DBElement) As Task(Of Video.Details.TVShow)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] SearchTVShow: No host initialized! Abort!")
                Return Nothing
            End If

            Dim kTVShows As VideoLibrary.GetTVShowsResponse

            Dim tPathAndFilename As PathAndFilename = GetPathAndFilename(tDBElement, Enums.ContentType.TVShow)
            Dim strRemotePath As String = GetRemotePath(tPathAndFilename.strPath)

            If Not String.IsNullOrEmpty(strRemotePath) Then
                Try
                    Dim filter As New List.Filter.TVShowsAnd With {.and = New List(Of Object)}
                    Dim filterRule As New List.Filter.Rule.TVShows With {
                        .field = List.Filter.Fields.TVShows.path,
                        .Operator = List.Filter.Operators.Is,
                        .value = strRemotePath
                    }
                    filter.and.Add(filterRule)

                    kTVShows = Await _kodi.VideoLibrary.GetTVShows(filter:=filter).ConfigureAwait(False)

                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name)
                    Return Nothing
                End Try
            Else
                logger.Error(String.Format("[APIKodi] [{0}] SearchTVShow: ""{1}"" | Source not mapped!", _currenthost.Label, tDBElement.Source.Path))
                Fail(ReasonNotMapped(tDBElement))
                Return Nothing
            End If

            If kTVShows IsNot Nothing Then
                If kTVShows.tvshows IsNot Nothing Then
                    If kTVShows.tvshows.Count = 1 Then
                        logger.Trace(String.Format("[APIKodi] [{0}] SearchTVShow: ""{1}"" | OK, found in host database! [ID:{2}]", _currenthost.Label, tDBElement.ShowPath, kTVShows.tvshows.Item(0).tvshowid))
                        Return kTVShows.tvshows.Item(0)
                    ElseIf kTVShows.tvshows.Count > 1 Then
                        logger.Warn(String.Format("[APIKodi] [{0}] SearchTVShow: ""{1}"" | MORE THAN ONE tv show found in host database!", _currenthost.Label, tDBElement.ShowPath))
                        Fail(ReasonDuplicate())
                        Return Nothing
                    Else
                        logger.Warn(String.Format("[APIKodi] [{0}] SearchTVShow: ""{1}"" | NOT found in host database!", _currenthost.Label, tDBElement.ShowPath))
                        _isAbsent = True
                        Return Nothing
                    End If
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] SearchTVShow: ""{1}"" | NOT found in host database!", _currenthost.Label, tDBElement.ShowPath))
                    _isAbsent = True
                    Return Nothing
                End If
            Else
                logger.Error(String.Format("[APIKodi] [{0}] SearchTVShow: ""{1}"" | No connection to Host!", _currenthost.Label, tDBElement.ShowPath))
                Return Nothing
            End If
        End Function

        ''' <summary>
        ''' Seasons and episodes of a show that could not be updated, and why
        ''' </summary>
        Friend ReadOnly Property Problems As New List(Of KeyValuePair(Of String, String))
        ''' <summary>
        ''' Why the last update failed, in words for the user
        ''' </summary>
        Friend ReadOnly Property FailureReason As String
            Get
                Return If(String.IsNullOrEmpty(_failureReason), Master.eLang.GetString(99999, "Kodi did not accept the change. The log contains the details."), _failureReason)
            End Get
        End Property

        Private _failureReason As String = String.Empty
        ''' <summary>
        ''' Kodi has answered the search, and does not have the item
        ''' </summary>
        Private _isAbsent As Boolean
        ''' <summary>
        ''' Kodi does not have the item, and could not search for it because it was scanning its library already
        ''' </summary>
        Friend Property IsBusy As Boolean
        ''' <summary>
        ''' Keeps the first reason, the others are its consequences
        ''' </summary>
        ''' <returns>Always False</returns>
        Private Function Fail(ByVal reason As String) As Boolean
            If String.IsNullOrEmpty(_failureReason) Then _failureReason = reason
            Return False
        End Function

        Private Shared Function ReasonAnswer(ByVal answer As String) As String
            Return String.Format(Master.eLang.GetString(99999, "Kodi answered with an error: {0}"), answer)
        End Function

        Private Shared Function ReasonDuplicate() As String
            Return Master.eLang.GetString(99999, "Kodi has this file more than once in its library, so Ember cannot tell which one to update.")
        End Function

        Private Shared Function ReasonNotMapped(ByVal tDBElement As Database.DBElement) As String
            Return String.Format(Master.eLang.GetString(99999, "The folder ""{0}"" has no matching Kodi folder in the settings of the Kodi Interface."), If(tDBElement.Source?.Path, tDBElement.ShowPath))
        End Function

        Friend Shared Function ReasonNotFound() As String
            Return Master.eLang.GetString(99999, "Kodi searched the folder again, but this is still not in its library.")
        End Function

        Private Shared Function ReasonBusy() As String
            Return Master.eLang.GetString(99999, "Kodi is scanning its library and does not have this item yet. Send it again when the scan has finished.")
        End Function

        Private Shared Function ReasonNoEpisodes() As String
            Return Master.eLang.GetString(99999, "The video files in this folder have no season and episode number in their names, so Kodi cannot add them as a TV show. Rename the episodes, for example S01E01. If these are movies, move them to a movie folder. Then update Ember and send the show again.")
        End Function
        ''' <summary>
        ''' True if the folder has videos, and none of them can be recognized as an episode
        ''' </summary>
        Private Shared Function HasNoNumberedEpisodes(ByVal showPath As String) As Boolean
            Try
                Dim videos = Directory.EnumerateFiles(showPath, "*", SearchOption.AllDirectories).Where(Function(f) Master.eSettings.FileSystemValidExts.Contains(Path.GetExtension(f).ToLower)).ToList
                Return videos.Count > 0 AndAlso Not videos.Any(Function(f) Scanner.RegexGetTVEpisode(f, -1).Count > 0)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException
                Return False
            End Try
        End Function

        Private Shared Function ReasonJoined(ByVal files As IEnumerable(Of String)) As String
            Return String.Format(Master.eLang.GetString(99999, "Kodi has joined these files into one movie: {0}. It does that with names that differ only in the number of the part. To keep them apart, write the number as a word, for example ""Part One"" (video, NFO file and images). Then update Ember, and clean and update the library of Kodi."), String.Join(", ", files))
        End Function

        Friend Shared Function HasUnreachableHosts() As Boolean
            SyncLock _unreachable
                Return _unreachable.Count > 0
            End SyncLock
        End Function

        Friend Shared Function Describe(ByVal tDBElement As Database.DBElement) As String
            If tDBElement Is Nothing Then Return String.Empty
            Dim show = If(tDBElement.TVShow Is Nothing OrElse String.IsNullOrEmpty(tDBElement.TVShow.Title), Path.GetFileName(If(tDBElement.ShowPath, String.Empty)), tDBElement.TVShow.Title)
            Select Case tDBElement.ContentType
                Case Enums.ContentType.Movie
                    Return tDBElement.Movie.Title
                Case Enums.ContentType.MovieSet
                    Return tDBElement.MovieSet.Title
                Case Enums.ContentType.TVEpisode
                    Return String.Format("{0} S{1:00}E{2:00} {3}", show, tDBElement.TVEpisode.Season, tDBElement.TVEpisode.Episode, tDBElement.TVEpisode.Title).Trim
                Case Enums.ContentType.TVSeason
                    Return String.Format("{0}: {1} {2}", show, Master.eLang.GetString(650, "Season"), tDBElement.TVSeason.Season)
                Case Else
                    Return show
            End Select
        End Function
        ''' <summary>
        ''' Kodi only knows seasons with episodes. Ember also lists seasons, mostly the specials, without any video.
        ''' </summary>
        Private Shared Function HasOnlyMissingEpisodes(ByVal tSeason As Database.DBElement) As Boolean
            If Not tSeason.ShowIDSpecified Then Return False
            Using sqlCommand = Master.DB.MyVideosDBConn.CreateCommand
                sqlCommand.CommandText = String.Format("SELECT COUNT(*) > 0 AND MAX(idFile) = -1 FROM episode WHERE idShow={0} AND Season={1};", tSeason.ShowID, tSeason.TVSeason.Season)
                Dim result = sqlCommand.ExecuteScalar
                'a new show may not have its episodes in the database yet
                Return result IsNot Nothing AndAlso Not DBNull.Value.Equals(result) AndAlso Convert.ToInt32(result) = 1
            End Using
        End Function

        Private Sub RememberChange()
            SyncLock _changedHosts
                _changedHosts(String.Concat(_currenthost.Address, ":", _currenthost.Port)) = _currenthost
            End SyncLock
        End Sub

        Friend Shared Function HasChangedHosts() As Boolean
            SyncLock _changedHosts
                Return _changedHosts.Count > 0
            End SyncLock
        End Function
        ''' <summary>
        ''' Kodi shows changed details in its lists at once, but the rows on the home screen are only read again after a library scan.
        ''' The scan of a folder that does not exist ends immediately, Kodi neither scans nor cleans anything.
        ''' </summary>
        Friend Shared Async Function ReloadHomeScreens() As Task
            Dim hosts As List(Of Host)
            SyncLock _changedHosts
                hosts = _changedHosts.Values.ToList
                _changedHosts.Clear()
            End SyncLock
            For Each tHost In hosts
                Try
                    Dim api As New APIKodi(tHost, True)
                    If Not Await api.GetConnectionToHost.ConfigureAwait(False) Then Continue For
                    'a second scan request would stop a running scan, which reloads the home screen at its end anyway
                    If Await api.IsScanningVideo.ConfigureAwait(False) Then Continue For
                    Await api._kodi.VideoLibrary.Scan("special://temp/ember-reload-home-screen/", False).ConfigureAwait(False)
                    logger.Trace(String.Format("[APIKodi] [{0}] ReloadHomeScreens", tHost.Label))
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name)
                End Try
            Next
        End Function

        Private Async Function Ping() As Task
            Dim answer = _kodi.JSONRPC.Ping
            If Await Task.WhenAny(answer, Task.Delay(PingTimeout)).ConfigureAwait(False) IsNot answer Then
                'the late answer is not needed, but its error has to be observed
                Dim ignored = answer.ContinueWith(Sub(f) logger.Trace(f.Exception, "Late answer"), TaskContinuationOptions.OnlyOnFaulted)
                Throw New TimeoutException(String.Format("No answer within {0} ms", PingTimeout))
            End If
            Await answer.ConfigureAwait(False)
        End Function
        ''' <summary>
        ''' Looks quietly if a Kodi is running again. A Kodi that is scanning its library is busy enough.
        ''' </summary>
        Friend Shared Async Function IsBack(ByVal host As KodiInterface.Host) As Task(Of Boolean)
            Dim api As New APIKodi(host, True)
            Try
                Await api.Ping().ConfigureAwait(False)
                If Await api.IsScanRunning.ConfigureAwait(False) Then Return False
            Catch ex As Exception
                logger.Trace(String.Format("[APIKodi] [{0}] IsBack | Not yet: {1}", host.Label, ex.Message))
                Return False
            End Try
            Dim address = String.Concat(host.Address, ":", host.Port)
            SyncLock _unreachable
                _unreachable.Remove(address)
                _announced.Remove(address)
                _announcedScans.Remove(address)
            End SyncLock
            Return True
        End Function
        ''' <summary>
        ''' Tells the user once for each scan that the changes have to wait
        ''' </summary>
        Friend Shared Sub AnnounceScan(ByVal host As KodiInterface.Host)
            SyncLock _unreachable
                If Not _announcedScans.Add(String.Concat(host.Address, ":", host.Port)) Then Return
            End SyncLock
            Notifications.NewNotification(Notifications.Type.Information, Master.eLang.GetString(1422, "Kodi Interface"),
                                          String.Format(Master.eLang.GetString(99999, "The Kodi ""{0}"" is scanning its library. Ember sends the changes for new items when it has finished."), host.Label))
        End Sub
        ''' <summary>
        ''' True if the Kodi answers and does not have this item
        ''' </summary>
        Friend Shared Async Function IsMissing(ByVal host As KodiInterface.Host, ByVal tDBElement As Database.DBElement) As Task(Of Boolean)
            Dim api As New APIKodi(host, True)
            Return Await api.GetMediaID(tDBElement).ConfigureAwait(False) = -1 AndAlso Await api.GetConnectionToHost.ConfigureAwait(False)
        End Function

        Public Async Function GetConnectionToHost() As Task(Of Boolean)
            Dim address = String.Concat(_currenthost.Address, ":", _currenthost.Port)
            If _automatic Then
                SyncLock _unreachable
                    Dim lastFailure As Date
                    If _unreachable.TryGetValue(address, lastFailure) AndAlso (Date.UtcNow - lastFailure).TotalSeconds < RetryAfterSeconds Then
                        logger.Warn(String.Format("[APIKodi] [{0}] GetConnectionToHost | Skipped, the host did not answer a moment ago", _currenthost.Label))
                        Return False
                    End If
                End SyncLock
            End If
            Try
                Await Ping().ConfigureAwait(False)
                _currenthost.APIVersionInfo = Await GetHostJSONVersion().ConfigureAwait(False)
                SyncLock _unreachable
                    _unreachable.Remove(address)
                    _announced.Remove(address)
                End SyncLock
                Return True
            Catch ex As Exception
                Dim isNew As Boolean
                SyncLock _unreachable
                    _unreachable(address) = Date.UtcNow
                    isNew = _announced.Add(address)
                End SyncLock
                If _automatic Then
                    'a Kodi that is switched off is normal, not an error
                    Dim notice = String.Format(Master.eLang.GetString(99999, "The Kodi ""{0}"" did not answer. It is probably switched off. Ember sends the changes when it is running again."), _currenthost.Label)
                    logger.Warn(ex, notice)
                    'once is enough, until it has been running again
                    If isNew Then Notifications.NewNotification(Notifications.Type.Warning, Master.eLang.GetString(1422, "Kodi Interface"), notice)
                    Return False
                End If
                Dim text = String.Format(Master.eLang.GetString(99999, "The Kodi ""{0}"" did not answer. It may be switched off. Your changes are saved in Ember."), _currenthost.Label)
                logger.Error(ex, text)
                Notifications.NewNotification(Notifications.Type.Error, Master.eLang.GetString(1422, "Kodi Interface"), text)
                Return False
            End Try
        End Function

        Public Async Function TestConnectionToHostd() As Task(Of Boolean)
            Try
                Dim Response = Await _kodi.JSONRPC.Ping
                Return True
            Catch ex As Exception
                Dim text = String.Format(Master.eLang.GetString(99999, "The Kodi ""{0}"" did not answer. It may be switched off, or its address is wrong."), _currenthost.Label)
                logger.Error(ex, text)
                Notifications.NewNotification(Notifications.Type.Error, Master.eLang.GetString(1422, "Kodi Interface"), text)
                Return False
            End Try
        End Function
        ''' <summary>
        ''' Update movie details at Kodi
        ''' </summary>
        ''' <param name="mDBElement">Movie as DBElement</param>
        ''' <param name="SendHostNotification">Send notification to host</param>
        ''' <returns>true=Update successfull, false=error or movie not found in KodiDB</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation, main code by DanCooper
        ''' updates all movie fields which are filled/set in Ember (also paths of images)
        ''' at the moment the movie to update on host is identified by searching and comparing filename of movie(special handling for DVDs/Blurays), meaning there might be problems when filename is appearing more than once in movie library
        ''' </remarks>
        Public Async Function UpdateInfo_Movie(ByVal mDBElement As Database.DBElement, ByVal blnSendHostNotification As Boolean, ByVal GenericSubEvent As IProgress(Of GenericSubEventCallBackAsync), ByVal GenericMainEvent As IProgress(Of GenericEventCallBackAsync)) As Task(Of Boolean)
            _failureReason = String.Empty
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] UpdateInfo_Movie: No host initialized! Abort!")
                Return False
            End If

            Dim bIsNew As Boolean = False

            Try
                logger.Trace(String.Format("[APIKodi] [{0}] UpdateInfo_Movie: ""{1}"" | Start syncing process...", _currenthost.Label, mDBElement.Movie.Title))

                'search Movie ID in Kodi DB
                Dim KodiElement As Video.Details.Movie = Await GetFullDetailsByID_Movie(Await GetMediaID(mDBElement))

                If KodiElement Is Nothing AndAlso _joinedFiles IsNot Nothing Then
                    'a scan does not separate them
                    Return Fail(ReasonJoined(_joinedFiles))
                End If

                'scan movie path
                If KodiElement Is Nothing Then
                    logger.Trace(String.Format("[APIKodi] [{0}] UpdateMovieInfo: ""{1}"" | NOT found in database, scan directory on host...", _currenthost.Label, mDBElement.Movie.Title))
                    If Await VideoLibrary_ScanPath(mDBElement).ConfigureAwait(False) Then
                        Await WaitForScan(ScanWaitItem).ConfigureAwait(False)
                        KodiElement = Await GetFullDetailsByID_Movie(Await GetMediaID(mDBElement))
                        If KodiElement IsNot Nothing Then bIsNew = True
                    Else
                        logger.Warn(String.Format("[APIKodi] [{0}] UpdateMovieInfo: ""{1}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.Movie.Title))
                        Fail(ReasonNotFound())
                        Return False
                    End If
                End If

                If KodiElement IsNot Nothing Then

                    'string or string.empty
                    Dim mDateAdded As String = If(mDBElement.Movie.DateAddedSpecified, mDBElement.Movie.DateAdded, Nothing)
                    Dim mMPAA As String = mDBElement.Movie.MPAA
                    Dim mOriginalTitle As String = mDBElement.Movie.OriginalTitle
                    Dim mOutline As String = mDBElement.Movie.Outline
                    Dim mPlot As String = mDBElement.Movie.Plot
                    Dim mPremiered As String = mDBElement.Movie.Premiered
                    Dim mSet As String = If(mDBElement.Movie.SetsSpecified, mDBElement.Movie.Sets.Items(0).Title, String.Empty)
                    Dim mSortTitle As String = mDBElement.Movie.SortTitle
                    Dim mTagline As String = mDBElement.Movie.Tagline
                    Dim mTitle As String = mDBElement.Movie.Title
                    Dim mTrailer As String = If(Not String.IsNullOrEmpty(mDBElement.Trailer.LocalFilePath), GetRemotePath(mDBElement.Trailer.LocalFilePath), If(mDBElement.Movie.TrailerSpecified, mDBElement.Movie.Trailer, String.Empty))
                    If mTrailer Is Nothing Then mTrailer = String.Empty

                    'digit grouping symbol for Votes count
                    Dim mVotes As String = If(Not String.IsNullOrEmpty(mDBElement.Movie.Votes), mDBElement.Movie.Votes, Nothing)
                    If Master.eSettings.GeneralDigitGrpSymbolVotes Then
                        If mDBElement.Movie.VotesSpecified Then
                            Dim vote As String = Double.Parse(mDBElement.Movie.Votes, CultureInfo.InvariantCulture).ToString("N0", CultureInfo.CurrentCulture)
                            If vote IsNot Nothing Then
                                mVotes = vote
                            End If
                        End If
                    End If

                    'integer or 0
                    'Kodi knows best what has been watched, Ember only adds to it
                    Dim mPlaycount As Integer? = Nothing
                    Dim mLastPlayed As String = Nothing
                    Dim iEmberPlaycount As Integer = If(mDBElement.Movie.PlayCountSpecified, CType(mDBElement.Movie.PlayCount, Integer), 0)
                    If iEmberPlaycount > KodiElement.playcount Then
                        mPlaycount = iEmberPlaycount
                        If Not String.IsNullOrEmpty(mDBElement.Movie.LastPlayed) Then mLastPlayed = mDBElement.Movie.LastPlayed
                    End If
                    Dim mRating As Double? = If(mDBElement.Movie.RatingSpecified, CType(Double.Parse(mDBElement.Movie.Rating, CultureInfo.InvariantCulture).ToString("N1", CultureInfo.CurrentCulture), Double), New Double?)
                    Dim mRuntime As Integer? = Nothing
                    If mDBElement.Movie.RuntimeSpecified AndAlso Integer.TryParse(mDBElement.Movie.Runtime, 0) Then
                        mRuntime = CType(mDBElement.Movie.Runtime, Integer) * 60 'API requires runtime in seconds
                    End If
                    Dim mTop250 As Integer = mDBElement.Movie.Top250
                    Dim mUserRating As Integer? = If(mDBElement.Movie.UserRating > 0, mDBElement.Movie.UserRating, New Integer?)
                    Dim mYear As Integer? = If(mDBElement.Movie.YearSpecified, CType(mDBElement.Movie.Year, Integer), New Integer?)

                    'arrays
                    'Countries
                    Dim mCountryList As List(Of String) = WithoutBlanks(mDBElement.Movie.Countries)

                    'Directors
                    Dim mDirectorList As List(Of String) = WithoutBlanks(mDBElement.Movie.Directors)

                    'Genres
                    Dim mGenreList As List(Of String) = WithoutBlanks(mDBElement.Movie.Genres)

                    'Studios
                    Dim mStudioList As List(Of String) = WithoutBlanks(mDBElement.Movie.Studios)

                    'Tags
                    Dim mTagList As List(Of String) = WithoutBlanks(mDBElement.Movie.Tags)

                    'TVShowLinks
                    Dim mTVShowLinks As List(Of String) = WithoutBlanks(mDBElement.Movie.ShowLinks)

                    'Writers (Credits)
                    Dim mWriterList As List(Of String) = WithoutBlanks(mDBElement.Movie.Credits)


                    'string or null/nothing
                    Dim mBanner As String = If(mDBElement.ImagesContainer.Banner.LocalFilePathSpecified,
                                                  GetRemotePath(mDBElement.ImagesContainer.Banner.LocalFilePath), Nothing)
                    Dim mClearArt As String = If(mDBElement.ImagesContainer.ClearArt.LocalFilePathSpecified,
                                                  GetRemotePath(mDBElement.ImagesContainer.ClearArt.LocalFilePath), Nothing)
                    Dim mClearLogo As String = If(mDBElement.ImagesContainer.ClearLogo.LocalFilePathSpecified,
                                                  GetRemotePath(mDBElement.ImagesContainer.ClearLogo.LocalFilePath), Nothing)
                    Dim mDiscArt As String = If(mDBElement.ImagesContainer.DiscArt.LocalFilePathSpecified,
                                                  GetRemotePath(mDBElement.ImagesContainer.DiscArt.LocalFilePath), Nothing)
                    Dim mFanart As String = If(mDBElement.ImagesContainer.Fanart.LocalFilePathSpecified,
                                                 GetRemotePath(mDBElement.ImagesContainer.Fanart.LocalFilePath), Nothing)
                    Dim mKeyart As String = If(mDBElement.ImagesContainer.Keyart.LocalFilePathSpecified,
                                                 GetRemotePath(mDBElement.ImagesContainer.Keyart.LocalFilePath), Nothing)
                    Dim mLandscape As String = If(mDBElement.ImagesContainer.Landscape.LocalFilePathSpecified,
                                                  GetRemotePath(mDBElement.ImagesContainer.Landscape.LocalFilePath), Nothing)
                    Dim mPoster As String = If(mDBElement.ImagesContainer.Poster.LocalFilePathSpecified,
                                                  GetRemotePath(mDBElement.ImagesContainer.Poster.LocalFilePath), Nothing)

                    'all image paths will be set in artwork object
                    Dim mArtwork As New Dictionary(Of String, String) From {
                        {"banner", mBanner},
                        {"clearart", mClearArt},
                        {"clearlogo", mClearLogo},
                        {"discart", mDiscArt},
                        {"fanart", mFanart},
                        {"keyart", mKeyart},
                        {"landscape", mLandscape},
                        {"poster", mPoster}
                    }
                    'images that Ember does not know stay in Kodi
                    mArtwork = GetArtworkChanges(mArtwork, KodiElement.art, GetNumberedFanart(mDBElement))

                    'UniquieIDs
                    Dim mUniqueID = GetUniqueIDChanges(mDBElement.Movie.UniqueIDs.Items.Select(Function(f) New KeyValuePair(Of String, String)(f.Type, f.Value)), KodiElement.uniqueid)

                    'Ratings
                    Dim mRatings As New Dictionary(Of String, Video.Rating)
                    For Each nRating In mDBElement.Movie.Ratings.Items.Where(Function(f) f.ValueNormalizedSpezified)
                        mRatings(nRating.Type) = New Video.Rating With {
                                     .[default] = nRating.IsDefault,
                                     .rating = nRating.ValueNormalized,
                                     .votes = nRating.Votes
                                     }
                    Next
                    'remove other ratings stored in Kodi's database
                    If mRatings.Count > 0 AndAlso KodiElement.ratings IsNot Nothing Then
                        For Each oldRating In KodiElement.ratings.Where(Function(f) Not mRatings.ContainsKey(f.Key))
                            mRatings.Add(oldRating.Key, Nothing)
                        Next
                    End If

                    Dim response As String = Await _kodi.VideoLibrary.SetMovieDetails(
                        KodiElement.movieid,
                        art:=mArtwork,
                        country:=mCountryList,
                        dateadded:=mDateAdded,
                        director:=mDirectorList,
                        genre:=mGenreList,
                        lastplayed:=mLastPlayed,
                        mpaa:=mMPAA,
                        originaltitle:=mOriginalTitle,
                        playcount:=mPlaycount,
                        plot:=mPlot,
                        plotoutline:=mOutline,
                        premiered:=mPremiered,
                        rating:=mRating,
                        ratings:=mRatings,
                        runtime:=mRuntime,
                        set:=mSet,
                        showlink:=mTVShowLinks,
                        sorttitle:=mSortTitle,
                        studio:=mStudioList,
                        tag:=mTagList,
                        tagline:=mTagline,
                        title:=mTitle,
                        top250:=mTop250,
                        trailer:=mTrailer,
                        uniqueid:=mUniqueID,
                        userrating:=mUserRating,
                        votes:=mVotes,
                        writer:=mWriterList,
                        year:=mYear
                        ).ConfigureAwait(False)

                    If response.Contains("error") Then
                        logger.Error(String.Format("[APIKodi] [{0}] UpdateInfo_Movie: {1}", _currenthost.Label, response))
                        Fail(ReasonAnswer(response))
                        Return False
                    Else
                        'Remove old textures (cache)
                        Await RemoveTextures(mDBElement)

                        'Send message to Kodi?
                        If blnSendHostNotification = True Then
                            Await SendMessage("Ember Media Manager", If(bIsNew, Master.eLang.GetString(881, "Added"), Master.eLang.GetString(1408, "Updated")) & ": " & mDBElement.Movie.Title).ConfigureAwait(False)
                        End If

                        logger.Trace(String.Format("[APIKodi] [{0}] UpdateInfo_Movie: ""{1}"" | {2} on host", _currenthost.Label, mDBElement.Movie.Title, If(bIsNew, "Added", "Updated")))
                        RememberChange()
                        Return True
                    End If
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] UpdateInfo_Movie: ""{1}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.Movie.Title))
                    Fail(ReasonNotFound())
                    Return False
                End If

            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Fail(ReasonAnswer(ex.GetBaseException.Message))
                Return False
            End Try
        End Function
        ''' <summary>
        ''' Update movieset details at Kodi
        ''' </summary>
        ''' <param name="mDBElement">MovieSet as DBElement</param>
        ''' <param name="SendHostNotification">Send notification to host</param>
        ''' <returns>true=Update successfull, false=error or movieset not found in KodiDB</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation, main code by DanCooper
        ''' updates all movieset fields which are filled/set in Ember (also paths of images)
        ''' </remarks>
        Public Async Function UpdateInfo_MovieSet(ByVal mDBElement As Database.DBElement, ByVal blnSendHostNotification As Boolean) As Task(Of Boolean)
            _failureReason = String.Empty
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] UpdateInfo_MovieSet: No host initialized! Abort!")
                Return False
            End If

            Dim bIsNew As Boolean = False

            Try
                logger.Trace(String.Format("[APIKodi] [{0}] UpdateInfo_MovieSet: ""{1}"" | Start syncing process...", _currenthost.Label, mDBElement.MovieSet.Title))

                'search MovieSet ID in Kodi DB
                Dim KodiElement As Video.Details.MovieSet = Await GetFullDetailsByID_MovieSet(Await GetMediaID(mDBElement))

                If KodiElement Is Nothing Then
                    logger.Warn(String.Format("[APIKodi] [{0}] UpdateInfo_MovieSet: ""{1}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.MovieSet.Title))
                    Fail(Master.eLang.GetString(99999, "Kodi has no movie set with this name."))
                    Return False
                    'what to do in this case?
                    'Await VideoLibrary_ScanPath(uMovieset).ConfigureAwait(False)
                    'Threading.Thread.Sleep(2000) 'TODO better solution for this?!
                    'KodiElement = Await GetFullDetailsByID_MovieSet(Await GetMediaID(uMovieset))
                    'If KodiElement IsNot Nothing Then bIsNew = True
                End If

                If KodiElement IsNot Nothing Then
                    'string or string.empty
                    Dim mTitle As String = mDBElement.MovieSet.Title
                    Dim mPlot As String = mDBElement.MovieSet.Plot

                    'string or null/nothing
                    Dim mBanner As String = If(mDBElement.ImagesContainer.Banner.LocalFilePathSpecified,
                                                  GetRemotePath_MovieSet(mDBElement.ImagesContainer.Banner.LocalFilePath), Nothing)
                    Dim mClearArt As String = If(mDBElement.ImagesContainer.ClearArt.LocalFilePathSpecified,
                                                  GetRemotePath_MovieSet(mDBElement.ImagesContainer.ClearArt.LocalFilePath), Nothing)
                    Dim mClearLogo As String = If(mDBElement.ImagesContainer.ClearLogo.LocalFilePathSpecified,
                                                  GetRemotePath_MovieSet(mDBElement.ImagesContainer.ClearLogo.LocalFilePath), Nothing)
                    Dim mDiscArt As String = If(mDBElement.ImagesContainer.DiscArt.LocalFilePathSpecified,
                                                  GetRemotePath_MovieSet(mDBElement.ImagesContainer.DiscArt.LocalFilePath), Nothing)
                    Dim mFanart As String = If(mDBElement.ImagesContainer.Fanart.LocalFilePathSpecified,
                                                 GetRemotePath_MovieSet(mDBElement.ImagesContainer.Fanart.LocalFilePath), Nothing)
                    Dim mKeyart As String = If(mDBElement.ImagesContainer.Keyart.LocalFilePathSpecified,
                                                  GetRemotePath_MovieSet(mDBElement.ImagesContainer.Keyart.LocalFilePath), Nothing)
                    Dim mLandscape As String = If(mDBElement.ImagesContainer.Landscape.LocalFilePathSpecified,
                                                  GetRemotePath_MovieSet(mDBElement.ImagesContainer.Landscape.LocalFilePath), Nothing)
                    Dim mPoster As String = If(mDBElement.ImagesContainer.Poster.LocalFilePathSpecified,
                                                  GetRemotePath_MovieSet(mDBElement.ImagesContainer.Poster.LocalFilePath), Nothing)

                    'all image paths will be set in artwork object
                    Dim mArtwork As New Dictionary(Of String, String) From {
                        {"banner", mBanner},
                        {"clearart", mClearArt},
                        {"clearlogo", mClearLogo},
                        {"discart", mDiscArt},
                        {"fanart", mFanart},
                        {"keyart", mKeyart},
                        {"landscape", mLandscape},
                        {"poster", mPoster}
                    }
                    'images that Ember does not know stay in Kodi
                    mArtwork = GetArtworkChanges(mArtwork, KodiElement.art)

                    Dim response As String = Await _kodi.VideoLibrary.SetMovieSetDetails(
                        KodiElement.setid,
                        art:=mArtwork,
                        plot:=mPlot,
                        title:=mTitle
                        ).ConfigureAwait(False)

                    If response.Contains("error") Then
                        logger.Error(String.Format("[APIKodi] [{0}] UpdateInfo_MovieSet: {1}", _currenthost.Label, response))
                        Fail(ReasonAnswer(response))
                        Return False
                    Else
                        'Remove old textures (cache)
                        Await RemoveTextures(mDBElement)

                        'Send message to Kodi?
                        If blnSendHostNotification = True Then
                            Await SendMessage("Ember Media Manager", If(bIsNew, Master.eLang.GetString(881, "Added"), Master.eLang.GetString(1408, "Updated")) & ": " & mDBElement.MovieSet.Title).ConfigureAwait(False)
                        End If
                        logger.Trace(String.Format("[APIKodi] [{0}] UpdateInfo_MovieSet: ""{1}"" | {2} on host", _currenthost.Label, mDBElement.MovieSet.Title, If(bIsNew, "Added", "Updated")))
                        RememberChange()
                        Return True
                    End If
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] UpdateInfo_MovieSet: ""{1}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.MovieSet.Title))
                    Fail(Master.eLang.GetString(99999, "Kodi has no movie set with this name."))
                    Return False
                End If

            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Fail(ReasonAnswer(ex.GetBaseException.Message))
                Return False
            End Try
        End Function
        ''' <summary>
        ''' Update episode details at Kodi
        ''' </summary>
        ''' <param name="mDBElement">TVEpisode as DBElement</param>
        ''' <param name="SendHostNotification">Send notification to host</param>
        ''' <returns>true=Update successfull, false=error or episode not found in KodiDB</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' updates all episode fields (also pathes of images)
        ''' at the moment episode on host is identified by searching and comparing filename of episode
        ''' </remarks>
        Public Async Function UpdateInfo_TVEpisode(ByVal mDBElement As Database.DBElement, ByVal blnSendHostNotification As Boolean, ByVal GenericSubEvent As IProgress(Of GenericSubEventCallBackAsync), ByVal GenericMainEvent As IProgress(Of GenericEventCallBackAsync)) As Task(Of Boolean)
            _failureReason = String.Empty
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] UpdateInfo_TVEpisode: No host initialized! Abort!")
                Return False
            End If

            Dim bIsNew As Boolean = False

            Try
                logger.Trace(String.Format("[APIKodi] [{0}] UpdateInfo_TVEpisode: ""{1}"" | Start syncing process...", _currenthost.Label, mDBElement.TVEpisode.Title))

                'search TV Episode ID in Kodi DB
                Dim KodiElement As Video.Details.Episode = Await GetFullDetailsByID_TVEpisode(Await GetMediaID(mDBElement))

                'scan tv show path
                If KodiElement Is Nothing Then
                    logger.Trace(String.Format("[APIKodi] [{0}] UpdateTVEpisodeInfo: ""{1}"" | NOT found in database, scan directory on host...", _currenthost.Label, mDBElement.TVEpisode.Title))
                    If Await VideoLibrary_ScanPath(mDBElement).ConfigureAwait(False) Then
                        Await WaitForScan(ScanWaitItem).ConfigureAwait(False)
                        KodiElement = Await GetFullDetailsByID_TVEpisode(Await GetMediaID(mDBElement))
                        If KodiElement IsNot Nothing Then bIsNew = True
                    Else
                        logger.Warn(String.Format("[APIKodi] [{0}] UpdateTVEpisodeInfo: ""{1}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.TVEpisode.Title))
                        Fail(ReasonNotFound())
                        Return False
                    End If
                End If

                If KodiElement IsNot Nothing Then

                    'string or string.empty
                    Dim mAired As String = mDBElement.TVEpisode.Aired
                    Dim mDateAdded As String = If(String.IsNullOrEmpty(mDBElement.TVEpisode.DateAdded), Nothing, mDBElement.TVEpisode.DateAdded)
                    Dim mPlot As String = mDBElement.TVEpisode.Plot
                    Dim mTitle As String = mDBElement.TVEpisode.Title

                    'digit grouping symbol for Votes count
                    Dim mVotes As String = If(Not String.IsNullOrEmpty(mDBElement.TVEpisode.Votes), mDBElement.TVEpisode.Votes, Nothing)
                    If Master.eSettings.GeneralDigitGrpSymbolVotes Then
                        If mDBElement.TVEpisode.VotesSpecified Then
                            Dim vote As String = Double.Parse(mDBElement.TVEpisode.Votes, CultureInfo.InvariantCulture).ToString("N0", CultureInfo.CurrentCulture)
                            If vote IsNot Nothing Then
                                mVotes = vote
                            End If
                        End If
                    End If

                    'integer or 0
                    'Kodi knows best what has been watched, Ember only adds to it
                    Dim mPlaycount As Integer? = Nothing
                    Dim mLastPlayed As String = Nothing
                    Dim iEmberPlaycount As Integer = If(mDBElement.TVEpisode.PlaycountSpecified, CType(mDBElement.TVEpisode.Playcount, Integer), 0)
                    If iEmberPlaycount > KodiElement.playcount Then
                        mPlaycount = iEmberPlaycount
                        If Not String.IsNullOrEmpty(mDBElement.TVEpisode.LastPlayed) Then mLastPlayed = mDBElement.TVEpisode.LastPlayed
                    End If
                    Dim mRating As Double? = If(mDBElement.TVEpisode.RatingSpecified, CType(Double.Parse(mDBElement.TVEpisode.Rating, CultureInfo.InvariantCulture).ToString("N1", CultureInfo.CurrentCulture), Double), New Double?)
                    Dim mRuntime As Integer? = Nothing
                    If mDBElement.TVEpisode.RuntimeSpecified AndAlso Integer.TryParse(mDBElement.TVEpisode.Runtime, 0) Then
                        mRuntime = CType(mDBElement.TVEpisode.Runtime, Integer) * 60 'API requires runtime in seconds
                    End If
                    Dim mUserRating As Integer? = If(mDBElement.TVEpisode.UserRating > 0, mDBElement.TVEpisode.UserRating, New Integer?)

                    'arrays
                    'Directors
                    Dim mDirectorList As List(Of String) = WithoutBlanks(mDBElement.TVEpisode.Directors)

                    'Writers (Credits)
                    Dim mWriterList As List(Of String) = WithoutBlanks(mDBElement.TVEpisode.Credits)

                    'string or null/nothing
                    Dim mFanart As String = If(mDBElement.ImagesContainer.Fanart.LocalFilePathSpecified,
                                                 GetRemotePath(mDBElement.ImagesContainer.Fanart.LocalFilePath), Nothing)
                    Dim mPoster As String = If(mDBElement.ImagesContainer.Poster.LocalFilePathSpecified,
                                                  GetRemotePath(mDBElement.ImagesContainer.Poster.LocalFilePath), Nothing)

                    'Artwork
                    Dim mArtwork As New Dictionary(Of String, String) From {
                        {"fanart", mFanart},
                        {"thumb", mPoster}
                    }
                    'images that Ember does not know stay in Kodi
                    mArtwork = GetArtworkChanges(mArtwork, KodiElement.art)

                    'UniquieIDs
                    Dim mUniqueID = GetUniqueIDChanges(mDBElement.TVEpisode.UniqueIDs.Items.Select(Function(f) New KeyValuePair(Of String, String)(f.Type, f.Value)), KodiElement.uniqueid)

                    'Ratings
                    Dim mRatings As New Dictionary(Of String, Video.Rating)
                    For Each nRating In mDBElement.TVEpisode.Ratings.Items.Where(Function(f) f.ValueNormalizedSpezified)
                        mRatings(nRating.Type) = New Video.Rating With {
                                     .[default] = nRating.IsDefault,
                                     .rating = nRating.ValueNormalized,
                                     .votes = nRating.Votes
                                     }
                    Next
                    'remove other ratings stored in Kodi's database
                    If mRatings.Count > 0 AndAlso KodiElement.ratings IsNot Nothing Then
                        For Each oldRating In KodiElement.ratings.Where(Function(f) Not mRatings.ContainsKey(f.Key))
                            mRatings.Add(oldRating.Key, Nothing)
                        Next
                    End If

                    Dim response As String = Await _kodi.VideoLibrary.SetEpisodeDetails(
                        KodiElement.episodeid,
                        art:=mArtwork,
                        dateadded:=mDateAdded,
                        director:=mDirectorList,
                        firstaired:=mAired,
                        lastplayed:=mLastPlayed,
                        playcount:=mPlaycount,
                        plot:=mPlot,
                        rating:=mRating,
                        ratings:=mRatings,
                        runtime:=mRuntime,
                        title:=mTitle,
                        uniqueid:=mUniqueID,
                        userrating:=mUserRating,
                        votes:=mVotes,
                        writer:=mWriterList
                        ).ConfigureAwait(False)

                    If response.Contains("error") Then
                        logger.Error(String.Format("[APIKodi] [{0}] UpdateInfo_TVEpisode: {1}", _currenthost.Label, response))
                        Fail(ReasonAnswer(response))
                        Return False
                    Else
                        'Remove old textures (cache)
                        Await RemoveTextures(mDBElement)

                        'Send message to Kodi?
                        If blnSendHostNotification = True Then
                            Await SendMessage("Ember Media Manager", If(bIsNew, Master.eLang.GetString(881, "Added"), Master.eLang.GetString(1408, "Updated")) & ": " & mDBElement.TVShow.Title & ": " & mDBElement.TVEpisode.Title).ConfigureAwait(False)
                        End If

                        logger.Trace(String.Format("[APIKodi] [{0}] UpdateInfo_TVEpisode: ""{1}"" | {2} on host", _currenthost.Label, mDBElement.TVEpisode.Title, If(bIsNew, "Added", "Updated")))
                        RememberChange()
                        Return True
                    End If
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] UpdateInfo_TVEpisode: ""{1}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.TVEpisode.Title))
                    Fail(ReasonNotFound())
                    Return False
                End If
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Fail(ReasonAnswer(ex.GetBaseException.Message))
                Return False
            End Try
        End Function
        ''' <summary>
        ''' Update season details at Kodi
        ''' </summary>
        ''' <param name="mDBElement">TVSeason as DBElement</param>
        ''' <param name="SendHostNotification">Send notification to host</param>
        ''' <returns>true=Update successfull, false=error or season not found in KodiDB</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation, main code by DanCooper
        ''' updates all movieset fields which are filled/set in Ember (also paths of images)
        ''' </remarks>
        Public Async Function UpdateInfo_TVSeason(ByVal mDBElement As Database.DBElement, ByVal blnSendHostNotification As Boolean, ByVal GenericSubEvent As IProgress(Of GenericSubEventCallBackAsync), ByVal GenericMainEvent As IProgress(Of GenericEventCallBackAsync)) As Task(Of Boolean)
            _failureReason = String.Empty
            If _kodi Is Nothing Then
                logger.Warn("[APIKodi] UpdateInfo_TVSeason: No host initialized! Abort!")
                Return False
            End If

            Dim bIsNew As Boolean = False

            If mDBElement.TVSeason.IsAllSeasons Then
                logger.Info(String.Format("[APIKodi] [{0}] UpdateInfo_TVSeason: ""{1}: Season {2}"" | Skip syncing process (* All Seasons entry can't be synced)", _currenthost.Label, mDBElement.ShowPath, mDBElement.TVSeason.Season))
                Return True
            End If

            Try
                If HasOnlyMissingEpisodes(mDBElement) Then
                    logger.Trace(String.Format("[APIKodi] [{0}] UpdateInfo_TVSeason: ""{1}: Season {2}"" | Skipped, there are no videos", _currenthost.Label, mDBElement.ShowPath, mDBElement.TVSeason.Season))
                    Return True
                End If
                logger.Trace(String.Format("[APIKodi] [{0}] UpdateInfo_TVSeason: ""{1}: Season {2}"" | Start syncing process...", _currenthost.Label, mDBElement.ShowPath, mDBElement.TVSeason.Season))

                'search TVSeason ID in Kodi DB
                Dim KodiElement As Video.Details.Season = Await GetFullDetailsByID_TVSeason(Await GetMediaID(mDBElement))

                'scan tv show path
                If KodiElement Is Nothing Then
                    logger.Trace(String.Format("[APIKodi] [{0}] UpdateTVSeasonInfo: ""{1}: Season {2}"" | NOT found in database, scan directory on host...", _currenthost.Label, mDBElement.ShowPath, mDBElement.TVSeason.Season))
                    If Await VideoLibrary_ScanPath(mDBElement).ConfigureAwait(False) Then
                        Await WaitForScan(ScanWaitItem).ConfigureAwait(False)
                        KodiElement = Await GetFullDetailsByID_TVSeason(Await GetMediaID(mDBElement))
                        If KodiElement IsNot Nothing Then bIsNew = True
                    Else
                        logger.Warn(String.Format("[APIKodi] [{0}] UpdateTVSeasonInfo: ""{1}: Season {2}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.ShowPath, mDBElement.TVSeason.Season))
                        Fail(ReasonNotFound())
                        Return False
                    End If
                End If

                If KodiElement IsNot Nothing Then
                    'string or string.empty
                    'Dim mTitle As String = mDBElement.TVSeason.Title

                    'string or null/nothing
                    Dim mBanner As String = If(mDBElement.ImagesContainer.Banner.LocalFilePathSpecified,
                                                  GetRemotePath(mDBElement.ImagesContainer.Banner.LocalFilePath), Nothing)
                    Dim mFanart As String = If(mDBElement.ImagesContainer.Fanart.LocalFilePathSpecified,
                                                 GetRemotePath(mDBElement.ImagesContainer.Fanart.LocalFilePath), Nothing)
                    Dim mLandscape As String = If(mDBElement.ImagesContainer.Landscape.LocalFilePathSpecified,
                                                  GetRemotePath(mDBElement.ImagesContainer.Landscape.LocalFilePath), Nothing)
                    Dim mPoster As String = If(mDBElement.ImagesContainer.Poster.LocalFilePathSpecified,
                                                  GetRemotePath(mDBElement.ImagesContainer.Poster.LocalFilePath), Nothing)

                    'Artwork
                    Dim mArtwork As New Dictionary(Of String, String) From {
                        {"banner", mBanner},
                        {"fanart", mFanart},
                        {"landscape", mLandscape},
                        {"poster", mPoster}
                    }
                    'images that Ember does not know stay in Kodi
                    mArtwork = GetArtworkChanges(mArtwork, KodiElement.art)

                    Dim response As String = Await _kodi.VideoLibrary.SetSeasonDetails(
                        KodiElement.seasonid,
                        art:=mArtwork
                        ).ConfigureAwait(False)

                    If response.Contains("error") Then
                        logger.Error(String.Format("[APIKodi] [{0}] UpdateInfo_TVSeason: {1}", _currenthost.Label, response))
                        Fail(ReasonAnswer(response))
                        Return False
                    Else
                        'Remove old textures (cache)
                        Await RemoveTextures(mDBElement)

                        'Send message to Kodi?
                        If blnSendHostNotification = True Then
                            Await SendMessage("Ember Media Manager", If(bIsNew, Master.eLang.GetString(881, "Added"), Master.eLang.GetString(1408, "Updated")) & ": " & mDBElement.TVShow.Title & ": Season " & mDBElement.TVSeason.Season).ConfigureAwait(False)
                        End If

                        'Sync Episodes
                        If mDBElement.EpisodesSpecified Then
                            For Each tEpisode As Database.DBElement In mDBElement.Episodes.Where(Function(f) f.FilenameSpecified)
                                If tEpisode.TVShow Is Nothing Then Master.DB.Load_TVShowInfoIntoDBElement(tEpisode, mDBElement)
                                If Not Await Task.Run(Function() UpdateInfo_TVEpisode(tEpisode, blnSendHostNotification, GenericSubEvent, GenericMainEvent)) Then Problems.Add(New KeyValuePair(Of String, String)(Describe(tEpisode), FailureReason))
                            Next
                        End If

                        logger.Trace(String.Format("[APIKodi] [{0}] UpdateInfo_TVSeason: ""{1}: Season {2}"" | {3} on host", _currenthost.Label, mDBElement.ShowPath, mDBElement.TVSeason.Season, If(bIsNew, "Added", "Updated")))
                        RememberChange()
                        Return True
                    End If
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] UpdateInfo_TVSeason: ""{1}: Season {2}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.ShowPath, mDBElement.TVSeason.Season))
                    Fail(ReasonNotFound())
                    Return False
                End If

            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Fail(ReasonAnswer(ex.GetBaseException.Message))
                Return False
            End Try
        End Function
        ''' <summary>
        ''' Update TVShow details at Kodi
        ''' </summary>
        ''' <param name="mDBElement">TVShow as DBElement</param>
        ''' <param name="SendHostNotification">Send notification to host</param>
        ''' <returns>true=Update successfull, false=error or show not found in KodiDB</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' updates all TVShow fields (also paths of images)
        ''' at the moment TVShow on host is identified by searching and comparing path of TVShow
        ''' </remarks>
        Public Async Function UpdateInfo_TVShow(ByVal mDBElement As Database.DBElement, ByVal blnSendHostNotification As Boolean, ByVal GenericSubEvent As IProgress(Of GenericSubEventCallBackAsync), ByVal GenericMainEvent As IProgress(Of GenericEventCallBackAsync)) As Task(Of Boolean)
            _failureReason = String.Empty
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] UpdateInfo_TVShow: No host initialized! Abort!")
                Return False
            End If

            Dim bIsNew As Boolean = False

            Try
                logger.Trace(String.Format("[APIKodi] [{0}] UpdateInfo_TVShow: ""{1}"" | Start syncing process...", _currenthost.Label, mDBElement.TVShow.Title))

                'search TVShow ID in Kodi DB
                Dim KodiElement As Video.Details.TVShow = Await GetFullDetailsByID_TVShow(Await GetMediaID(mDBElement))

                'scan tv show path
                If KodiElement Is Nothing Then
                    logger.Trace(String.Format("[APIKodi] [{0}] UpdateTVShowInfo: ""{1}"" | NOT found in database, scan directory on host...", _currenthost.Label, mDBElement.TVShow.Title))
                    If Await VideoLibrary_ScanPath(mDBElement).ConfigureAwait(False) Then
                        Await WaitForScan(ScanWaitItem).ConfigureAwait(False)
                        KodiElement = Await GetFullDetailsByID_TVShow(Await GetMediaID(mDBElement))
                        If KodiElement IsNot Nothing Then bIsNew = True
                    Else
                        logger.Warn(String.Format("[APIKodi] [{0}] UpdateTVShowInfo: ""{1}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.TVShow.Title))
                        Fail(If(HasNoNumberedEpisodes(mDBElement.ShowPath), ReasonNoEpisodes(), ReasonNotFound()))
                        Return False
                    End If
                End If

                If KodiElement IsNot Nothing Then

                    'TODO missing:
                    ' Dim mPlaycount As String = If(uTVShow.TVShow.PlayCountSpecified, uTVShow.TVShow.PlayCount, "0")
                    ' Dim mLastPlayed As String = If(uEpisode.TVEp.LastPlayedSpecified, Web.HttpUtility.JavaScriptStringEncode(uEpisode.TVEp.LastPlayed, True), "null")

                    'string or string.empty
                    Dim mEpisodeGuide As String = If(String.IsNullOrEmpty(mDBElement.TVShow.EpisodeGuide.URL), Nothing, mDBElement.TVShow.EpisodeGuide.URL)
                    Dim mMPAA As String = mDBElement.TVShow.MPAA
                    Dim mOriginalTitle As String = mDBElement.TVShow.OriginalTitle
                    Dim mPlot As String = mDBElement.TVShow.Plot
                    Dim mPremiered As String = mDBElement.TVShow.Premiered
                    Dim mSortTitle As String = mDBElement.TVShow.SortTitle
                    Dim mStatus As String = mDBElement.TVShow.Status
                    Dim mTitle As String = mDBElement.TVShow.Title

                    'digit grouping symbol for Votes count
                    Dim mVotes As String = If(Not String.IsNullOrEmpty(mDBElement.TVShow.Votes), mDBElement.TVShow.Votes, Nothing)
                    If Master.eSettings.GeneralDigitGrpSymbolVotes Then
                        If mDBElement.TVShow.VotesSpecified Then
                            Dim vote As String = Double.Parse(mDBElement.TVShow.Votes, CultureInfo.InvariantCulture).ToString("N0", CultureInfo.CurrentCulture)
                            If vote IsNot Nothing Then
                                mVotes = vote
                            End If
                        End If
                    End If

                    'integer or 0
                    Dim mRating As Double? = If(mDBElement.TVShow.RatingSpecified, CType(Double.Parse(mDBElement.TVShow.Rating, CultureInfo.InvariantCulture).ToString("N1", CultureInfo.CurrentCulture), Double), New Double?)
                    Dim mRuntime As Integer? = Nothing
                    Dim iMinutes As Integer
                    If mDBElement.TVShow.RuntimeSpecified AndAlso Integer.TryParse(mDBElement.TVShow.Runtime, iMinutes) Then mRuntime = iMinutes * 60 'API requires runtime in seconds
                    Dim mUserRating As Integer? = If(mDBElement.TVShow.UserRating > 0, mDBElement.TVShow.UserRating, New Integer?)

                    'arrays
                    'Genres
                    Dim mGenreList As List(Of String) = WithoutBlanks(mDBElement.TVShow.Genres)

                    'Studios
                    Dim mStudioList As List(Of String) = WithoutBlanks(mDBElement.TVShow.Studios)

                    'Tags
                    Dim mTagList As List(Of String) = WithoutBlanks(mDBElement.TVShow.Tags)

                    'string or null/nothing
                    Dim mBanner As String = If(mDBElement.ImagesContainer.Banner.LocalFilePathSpecified,
                                                  GetRemotePath(mDBElement.ImagesContainer.Banner.LocalFilePath), Nothing)
                    Dim mCharacterArt As String = If(mDBElement.ImagesContainer.CharacterArt.LocalFilePathSpecified,
                                               GetRemotePath(mDBElement.ImagesContainer.CharacterArt.LocalFilePath), Nothing)
                    Dim mClearArt As String = If(mDBElement.ImagesContainer.ClearArt.LocalFilePathSpecified,
                                                GetRemotePath(mDBElement.ImagesContainer.ClearArt.LocalFilePath), Nothing)
                    Dim mClearLogo As String = If(mDBElement.ImagesContainer.ClearLogo.LocalFilePathSpecified,
                                                GetRemotePath(mDBElement.ImagesContainer.ClearLogo.LocalFilePath), Nothing)
                    Dim mFanart As String = If(mDBElement.ImagesContainer.Fanart.LocalFilePathSpecified,
                                               GetRemotePath(mDBElement.ImagesContainer.Fanart.LocalFilePath), Nothing)
                    Dim mKeyart As String = If(mDBElement.ImagesContainer.Keyart.LocalFilePathSpecified,
                                                 GetRemotePath(mDBElement.ImagesContainer.Keyart.LocalFilePath), Nothing)
                    Dim mLandscape As String = If(mDBElement.ImagesContainer.Landscape.LocalFilePathSpecified,
                                              GetRemotePath(mDBElement.ImagesContainer.Landscape.LocalFilePath), Nothing)
                    Dim mPoster As String = If(mDBElement.ImagesContainer.Poster.LocalFilePathSpecified,
                                                 GetRemotePath(mDBElement.ImagesContainer.Poster.LocalFilePath), Nothing)

                    'Artwork
                    Dim mArtwork As New Dictionary(Of String, String) From {
                        {"banner", mBanner},
                        {"characterart", mCharacterArt},
                        {"clearart", mClearArt},
                        {"clearlogo", mClearLogo},
                        {"fanart", mFanart},
                        {"keyart", mKeyart},
                        {"landscape", mLandscape},
                        {"poster", mPoster}
                    }
                    'images that Ember does not know stay in Kodi
                    mArtwork = GetArtworkChanges(mArtwork, KodiElement.art, GetNumberedFanart(mDBElement))

                    'UniquieIDs
                    Dim mUniqueID = GetUniqueIDChanges(mDBElement.TVShow.UniqueIDs.Items.Select(Function(f) New KeyValuePair(Of String, String)(f.Type, f.Value)), KodiElement.uniqueid)

                    'Ratings
                    Dim mRatings As New Dictionary(Of String, Video.Rating)
                    For Each nRating In mDBElement.TVShow.Ratings.Items.Where(Function(f) f.ValueNormalizedSpezified)
                        mRatings(nRating.Type) = New Video.Rating With {
                                     .[default] = nRating.IsDefault,
                                     .rating = nRating.ValueNormalized,
                                     .votes = nRating.Votes
                                     }
                    Next
                    'remove other ratings stored in Kodi's database
                    If mRatings.Count > 0 AndAlso KodiElement.ratings IsNot Nothing Then
                        For Each oldRating In KodiElement.ratings.Where(Function(f) Not mRatings.ContainsKey(f.Key))
                            mRatings.Add(oldRating.Key, Nothing)
                        Next
                    End If

                    Dim response As String = Await _kodi.VideoLibrary.SetTVShowDetails(
                        KodiElement.tvshowid,
                        art:=mArtwork,
                        episodeguide:=mEpisodeGuide,
                        genre:=mGenreList,
                        mpaa:=mMPAA,
                        originaltitle:=mOriginalTitle,
                        plot:=mPlot,
                        premiered:=mPremiered,
                        rating:=mRating,
                        ratings:=mRatings,
                        runtime:=mRuntime,
                        sorttitle:=mSortTitle,
                        status:=mStatus,
                        studio:=mStudioList,
                        tag:=mTagList,
                        title:=mTitle,
                        uniqueid:=mUniqueID,
                        userrating:=mUserRating,
                        votes:=mVotes
                        ).ConfigureAwait(False)

                    'not supported right now in Ember
                    'thumbnail:=mposter, _
                    'fanart:=mFanart, _
                    'resume:=mresume, _
                    'playcount:=mplaycount, _
                    'lastplayed:=mlastplayed, _

                    If response.Contains("error") Then
                        logger.Error(String.Format("[APIKodi] [{0}] UpdateInfo_TVShow: {1}", _currenthost.Label, response))
                        Fail(ReasonAnswer(response))
                        Return False
                    Else
                        'Remove old textures (cache)
                        Await RemoveTextures(mDBElement)

                        'Send message to Kodi?
                        If blnSendHostNotification = True Then
                            Await SendMessage("Ember Media Manager", If(bIsNew, Master.eLang.GetString(881, "Added"), Master.eLang.GetString(1408, "Updated")) & ": " & mDBElement.TVShow.Title).ConfigureAwait(False)
                        End If

                        'Sync Episodes
                        If mDBElement.EpisodesSpecified Then
                            For Each tEpisode As Database.DBElement In mDBElement.Episodes.Where(Function(f) f.FilenameSpecified)
                                If tEpisode.TVShow Is Nothing Then Master.DB.Load_TVShowInfoIntoDBElement(tEpisode, mDBElement)
                                If Not Await Task.Run(Function() UpdateInfo_TVEpisode(tEpisode, blnSendHostNotification, GenericSubEvent, GenericMainEvent)) Then Problems.Add(New KeyValuePair(Of String, String)(Describe(tEpisode), FailureReason))
                            Next
                        End If

                        'Sync Seasons
                        If mDBElement.SeasonsSpecified Then
                            For Each tSeason As Database.DBElement In mDBElement.Seasons
                                If tSeason.TVShow Is Nothing Then Master.DB.Load_TVShowInfoIntoDBElement(tSeason, mDBElement)
                                If Not Await Task.Run(Function() UpdateInfo_TVSeason(tSeason, blnSendHostNotification, GenericSubEvent, GenericMainEvent)) Then Problems.Add(New KeyValuePair(Of String, String)(Describe(tSeason), FailureReason))
                            Next
                        End If

                        logger.Trace(String.Format("[APIKodi] [{0}] UpdateInfo_TVShow: ""{1}"" | {2} on host", _currenthost.Label, mDBElement.TVShow.Title, If(bIsNew, "Added", "Updated")))
                        RememberChange()
                        Return True
                    End If
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] UpdateInfo_TVShow: ""{1}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.TVShow.Title))
                    Fail(If(HasNoNumberedEpisodes(mDBElement.ShowPath), ReasonNoEpisodes(), ReasonNotFound()))
                    Return False
                End If
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Fail(ReasonAnswer(ex.GetBaseException.Message))
                Return False
            End Try
        End Function
        ''' <summary>
        ''' Clean video library of host
        ''' </summary>
        ''' <returns>string with status message, if failed: Nothing</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Public Async Function VideoLibrary_Clean() As Task(Of String)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] VideoLibrary_Clean: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                Dim response As String = String.Empty
                response = Await _kodi.VideoLibrary.Clean.ConfigureAwait(False)
                logger.Trace("[APIKodi] VideoLibrary_Clean: " & _currenthost.Label)
                VideoLibrary_OnCleanFinished()
                Return response
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Triggered as soon as cleaning of video library is finished
        ''' </summary>
        ''' <returns></returns>
        ''' <remarks>just an example for eventhandler</remarks>
        Private Sub VideoLibrary_OnCleanFinished()
            'Finished cleaning of video library
            Notifications.NewNotification(
                Notifications.Type.Information,
                Master.eLang.GetString(1422, "Kodi Interface"),
                String.Format("{0} | {1}: {2}",
                              _currenthost.Label,
                              Master.eLang.GetString(1450, "Cleaning Video Library"),
                              Master.eLang.GetString(362, "Done")
                              ))
        End Sub

        ''' <summary>
        ''' Triggered as soon as video library scan (whole database not specific folder!) is finished
        ''' </summary>
        ''' <returns></returns>
        ''' <remarks>just an example for eventhandler</remarks>
        Private Sub VideoLibrary_OnScanFinished()
            'Finished updating video library
            Notifications.NewNotification(
                Notifications.Type.Information,
                Master.eLang.GetString(1422, "Kodi Interface"),
                String.Format("{0} | {1}: {2}",
                              _currenthost.Label,
                              Master.eLang.GetString(1448, "Updating Video Library"),
                              Master.eLang.GetString(362, "Done")
                              ))
        End Sub
        ''' <summary>
        ''' Scan video library of Kodi host
        ''' </summary>
        ''' <returns>string with status message, if failed: Nothing</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Public Async Function VideoLibrary_Scan() As Task(Of String)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] VideoLibrary_Scan: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                Dim response As String = String.Empty
                response = Await _kodi.VideoLibrary.Scan.ConfigureAwait(False)
                logger.Trace("[APIKodi] VideoLibrary_Scan: " & _currenthost.Label)
                VideoLibrary_OnScanFinished()
                Return response
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Scan specific directory for new content
        ''' </summary>
        ''' <param name="tDBElement"></param>
        ''' <returns></returns>
        Public Async Function VideoLibrary_ScanPath(ByVal tDBElement As Database.DBElement) As Task(Of Boolean)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] VideoLibrary_ScanPath: No host initialized! Abort!")
                Return Nothing
            End If

            Dim strLocalPath As String = String.Empty

            Select Case tDBElement.ContentType
                Case Enums.ContentType.Movie
                    If FileUtils.Common.isBDRip(tDBElement.Filename) OrElse FileUtils.Common.isVideoTS(tDBElement.Filename) Then
                        strLocalPath = FileUtils.Common.GetMainPath(tDBElement.Filename).FullName
                    Else
                        If Path.GetFileNameWithoutExtension(tDBElement.Filename).ToLower = "video_ts" Then
                            strLocalPath = Directory.GetParent(Directory.GetParent(tDBElement.Filename).FullName).FullName
                        Else
                            strLocalPath = FileUtils.Common.GetMainPath(tDBElement.Filename).FullName
                        End If
                    End If
                Case Enums.ContentType.TVEpisode, Enums.ContentType.TVSeason, Enums.ContentType.TVShow
                    'workaround for bug in Kodi JSON (needs DirectorySeparatorChar at the end of path to recognize new tv shows)
                    If tDBElement.ShowPath.Contains(Path.DirectorySeparatorChar) Then
                        strLocalPath = String.Concat(tDBElement.ShowPath, Path.DirectorySeparatorChar)
                    ElseIf tDBElement.ShowPath.Contains(Path.AltDirectorySeparatorChar) Then
                        strLocalPath = String.Concat(tDBElement.ShowPath, Path.AltDirectorySeparatorChar)
                    End If
                Case Else
                    logger.Warn(String.Format("[APIKodi] [{0}] VideoLibrary_ScanPath: No videotype specified! Abort!", _currenthost.Label))
                    Return False
            End Select

            If strLocalPath.Contains(Path.DirectorySeparatorChar) AndAlso Not strLocalPath.EndsWith(Path.DirectorySeparatorChar) Then
                strLocalPath = String.Concat(strLocalPath, Path.DirectorySeparatorChar)
            ElseIf strLocalPath.Contains(Path.AltDirectorySeparatorChar) AndAlso Not strLocalPath.EndsWith(Path.AltDirectorySeparatorChar) Then
                strLocalPath = String.Concat(strLocalPath, Path.AltDirectorySeparatorChar)
            End If

            Dim strRemotePath As String = GetRemotePath(strLocalPath)
            If String.IsNullOrEmpty(strRemotePath) Then
                Return False
            End If
            If Await IsScanRunning().ConfigureAwait(False) Then
                logger.Info(String.Format("[APIKodi] [{0}] VideoLibrary_ScanPath: ""{1}"" | Not scanned, Kodi is scanning already", _currenthost.Label, strRemotePath))
                IsBusy = True
                Return Fail(ReasonBusy())
            End If
            logger.Trace(String.Format("[APIKodi] [{0}] VideoLibrary_ScanPaths: ""{1}"" | Start scanning process...", _currenthost.Label, strRemotePath))
            Dim strResponse = Await _kodi.VideoLibrary.Scan(strRemotePath).ConfigureAwait(False)
            If strResponse.ToLower.Contains("error") Then
                logger.Trace(String.Format("[APIKodi] [{0}] VideoLibrary_ScanPath: ""{1}"" | {2}", _currenthost.Label, strRemotePath, strResponse))
                Return False
            Else
                Return True
            End If
        End Function
        ''' <summary>
        ''' Send message to Kodi which is displayed as notification
        ''' </summary>
        ''' <param name="title">title of notification in Kodi</param>
        ''' <param name="message">message to display</param>
        ''' <returns>string with displayed message, if failed: Nothing</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Public Async Function SendMessage(ByVal strTitle As String, ByVal strMessage As String) As Task(Of String)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] SendMessage: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                Dim response = Await _kodi.GUI.ShowNotification(strTitle, strMessage, 2500).ConfigureAwait(False)
                Return response
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Remove Movie details at Kodi
        ''' </summary>
        ''' <param name="mDBElement">Movie as DBElement</param>
        ''' <param name="SendHostNotification">Send notification to host</param>
        ''' <returns>true=Remove successfull, false=error or movie not found in KodiDB</returns>
        ''' <remarks>
        ''' </remarks>
        Public Async Function Remove_Movie(ByVal mDBElement As Database.DBElement, ByVal blnSendHostNotification As Boolean, ByVal GenericSubEvent As IProgress(Of GenericSubEventCallBackAsync), ByVal GenericMainEvent As IProgress(Of GenericEventCallBackAsync)) As Task(Of Boolean)
            _failureReason = String.Empty
            _isAbsent = False
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] [Remove_Movie]: No host initialized! Abort!")
                Return False
            End If

            Try
                logger.Trace(String.Format("[APIKodi] [{0}] [Remove_Movie]: ""{1}"" | Start removing process...", _currenthost.Label, mDBElement.Movie.Title))

                'search Movie ID in Kodi DB
                Dim KodiElement As Video.Details.Movie = Await GetFullDetailsByID_Movie(Await GetMediaID(mDBElement))

                If KodiElement IsNot Nothing Then
                    Dim response = Await _kodi.VideoLibrary.RemoveMovie(KodiElement.movieid).ConfigureAwait(False)

                    If response.Contains("error") Then
                        logger.Error(String.Format("[APIKodi] [{0}] [Remove_Movie]: {1}", _currenthost.Label, response))
                        Fail(ReasonAnswer(response))
                        Return False
                    Else
                        'Send message to Kodi?
                        If blnSendHostNotification = True Then
                            Await SendMessage("Ember Media Manager", String.Format("{0}: {1}", Master.eLang.GetString(1024, "Removed"), mDBElement.Movie.Title)).ConfigureAwait(False)
                        End If
                        logger.Trace(String.Format("[APIKodi] [{0}] [Remove_Movie]: ""{1}"" | {2} on host", _currenthost.Label, mDBElement.Movie.Title, "Removed"))
                        Return True
                    End If
                ElseIf _isAbsent AndAlso String.IsNullOrEmpty(_failureReason) Then
                    logger.Trace(String.Format("[APIKodi] [{0}] [Remove_Movie]: ""{1}"" | Not on host, nothing to remove", _currenthost.Label, mDBElement.Movie.Title))
                    Return True
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] [Remove_Movie]: ""{1}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.Movie.Title))
                    Fail(Master.eLang.GetString(99999, "This is not in the library of Kodi."))
                    Return False
                End If

            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Fail(ReasonAnswer(ex.GetBaseException.Message))
                Return False
            End Try
        End Function
        ''' <summary>
        ''' Remove TVEpisode details at Kodi
        ''' </summary>
        ''' <param name="mDBElement">TVEpisode as DBElement</param>
        ''' <param name="SendHostNotification">Send notification to host</param>
        ''' <returns>true=Remove successfull, false=error or episode not found in KodiDB</returns>
        ''' <remarks>
        ''' </remarks>
        Public Async Function Remove_TVEpisode(ByVal mDBElement As Database.DBElement, ByVal blnSendHostNotification As Boolean, ByVal GenericSubEvent As IProgress(Of GenericSubEventCallBackAsync), ByVal GenericMainEvent As IProgress(Of GenericEventCallBackAsync)) As Task(Of Boolean)
            _failureReason = String.Empty
            _isAbsent = False
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] [Remove_TVEpisode]: No host initialized! Abort!")
                Return False
            End If

            Try
                'a duplicate in Ember: the episode itself is still there, so it stays in Kodi
                If GetOtherParts(mDBElement).Any(Function(f) f.TVEpisode.Season = mDBElement.TVEpisode.Season AndAlso f.TVEpisode.Episode = mDBElement.TVEpisode.Episode) Then
                    logger.Trace(String.Format("[APIKodi] [{0}] [Remove_TVEpisode]: ""{1}"" | Ember still has this episode, nothing to remove", _currenthost.Label, mDBElement.TVEpisode.Title))
                    Return True
                End If

                logger.Trace(String.Format("[APIKodi] [{0}] [Remove_TVEpisode]: ""{1}"" | Start removing process...", _currenthost.Label, mDBElement.TVEpisode.Title))

                'search TV Episode ID in Kodi DB
                Dim KodiElement As Video.Details.Episode = Await GetFullDetailsByID_TVEpisode(Await GetMediaID(mDBElement))

                If KodiElement IsNot Nothing Then
                    Dim response = Await _kodi.VideoLibrary.RemoveEpisode(KodiElement.episodeid).ConfigureAwait(False)

                    If response.Contains("error") Then
                        logger.Error(String.Format("[APIKodi] [{0}] [Remove_TVEpisode]: {1}", _currenthost.Label, response))
                        Fail(ReasonAnswer(response))
                        Return False
                    Else
                        'Send message to Kodi?
                        If blnSendHostNotification = True Then
                            Await SendMessage("Ember Media Manager", String.Format("{0}: {1}: {2}", Master.eLang.GetString(1024, "Removed"), mDBElement.TVShow.Title, mDBElement.TVEpisode.Title)).ConfigureAwait(False)
                        End If
                        logger.Trace(String.Format("[APIKodi] [{0}] [Remove_TVEpisode]: ""{1}"" | {2} on host", _currenthost.Label, mDBElement.TVEpisode.Title, "Removed"))
                        Return True
                    End If
                ElseIf _isAbsent AndAlso String.IsNullOrEmpty(_failureReason) Then
                    logger.Trace(String.Format("[APIKodi] [{0}] [Remove_TVEpisode]: ""{1}"" | Not on host, nothing to remove", _currenthost.Label, mDBElement.TVEpisode.Title))
                    Return True
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] [Remove_TVEpisode]: ""{1}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.TVEpisode.Title))
                    Fail(Master.eLang.GetString(99999, "This is not in the library of Kodi."))
                    Return False
                End If

            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Fail(ReasonAnswer(ex.GetBaseException.Message))
                Return False
            End Try
        End Function
        ''' <summary>
        ''' Remove TVShow details at Kodi
        ''' </summary>
        ''' <param name="mDBElement">TVShow as DBElement</param>
        ''' <param name="SendHostNotification">Send notification to host</param>
        ''' <returns>true=Remove successfull, false=error or tv show not found in KodiDB</returns>
        ''' <remarks>
        ''' </remarks>
        Public Async Function Remove_TVShow(ByVal mDBElement As Database.DBElement, ByVal blnSendHostNotification As Boolean, ByVal GenericSubEvent As IProgress(Of GenericSubEventCallBackAsync), ByVal GenericMainEvent As IProgress(Of GenericEventCallBackAsync)) As Task(Of Boolean)
            _failureReason = String.Empty
            _isAbsent = False
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] [Remove_TVShow]: No host initialized! Abort!")
                Return False
            End If

            Try
                logger.Trace(String.Format("[APIKodi] [{0}] [Remove_TVShow]: ""{1}"" | Start removing process...", _currenthost.Label, mDBElement.TVShow.Title))

                'search TVShow ID in Kodi DB
                Dim KodiElement As Video.Details.TVShow = Await GetFullDetailsByID_TVShow(Await GetMediaID(mDBElement))

                If KodiElement IsNot Nothing Then
                    Dim response = Await _kodi.VideoLibrary.RemoveTVShow(KodiElement.tvshowid).ConfigureAwait(False)

                    If response.Contains("error") Then
                        logger.Error(String.Format("[APIKodi] [{0}] [Remove_TVShow]: {1}", _currenthost.Label, response))
                        Fail(ReasonAnswer(response))
                        Return False
                    Else
                        'Remove old textures (cache)
                        Await RemoveTextures(mDBElement)

                        'Send message to Kodi?
                        If blnSendHostNotification = True Then
                            Await SendMessage("Ember Media Manager", String.Format("{0}: {1}", Master.eLang.GetString(1024, "Removed"), mDBElement.TVShow.Title)).ConfigureAwait(False)
                        End If

                        logger.Trace(String.Format("[APIKodi] [{0}] [Remove_TVShow]: ""{1}"" | {2} on host", _currenthost.Label, mDBElement.TVShow.Title, "Removed"))
                        Return True
                    End If
                ElseIf _isAbsent AndAlso String.IsNullOrEmpty(_failureReason) Then
                    logger.Trace(String.Format("[APIKodi] [{0}] [Remove_TVShow]: ""{1}"" | Not on host, nothing to remove", _currenthost.Label, mDBElement.TVShow.Title))
                    Return True
                Else
                    logger.Warn(String.Format("[APIKodi] [{0}] [Remove_TVShow]: ""{1}"" | NOT found on host! Abort!", _currenthost.Label, mDBElement.TVShow.Title))
                    Fail(Master.eLang.GetString(99999, "This is not in the library of Kodi."))
                    Return False
                End If
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Fail(ReasonAnswer(ex.GetBaseException.Message))
                Return False
            End Try
        End Function
        ''' <summary>
        ''' Remove a cached image by Texture ID
        ''' </summary>
        ''' <param name="ID">ID of Texture</param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Private Async Function RemoveTexture(ByVal intID As Integer) As Task(Of String)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] RemoveTexture: No host initialized! Abort!")
                Return Nothing
            End If

            Try
                Dim response = Await _kodi.Textures.RemoveTexture(intID)
                Return response
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Removes all cached images by a given path
        ''' </summary>
        ''' <param name="LocalPath"></param>
        ''' <returns></returns>
        ''' <remarks></remarks>
        Private Async Function RemoveTextures(ByVal tDBElement As Database.DBElement) As Task(Of Boolean)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] RemoveTextures: No host initialized! Abort!")
                Return False
            End If

            Try
                Dim TexturesResponce = Await GetTextures(tDBElement)
                If TexturesResponce IsNot Nothing Then
                    For Each tTexture In TexturesResponce.textures
                        Await RemoveTexture(tTexture.textureid)
                    Next
                Else
                    Return False
                End If
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return False
            End Try
            Return True
        End Function
        ''' <summary>
        ''' Scan video library of Kodi host
        ''' </summary>
        ''' <returns>string with status message, if failed: Nothing</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Public Async Function IsScanningVideo() As Task(Of Boolean)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] IsScanningVideo: No host initialized! Abort!")
                Return False
            End If

            Return (Await GetScanState(ScanStateTries).ConfigureAwait(False)).GetValueOrDefault
        End Function

        ''' <summary>
        ''' No answer does not mean that the scan has finished, so Kodi is asked again (reported by Viper_1st)
        ''' </summary>
        ''' <returns>Nothing if Kodi did not answer at all</returns>
        Private Async Function GetScanState(ByVal tries As Integer) As Task(Of Boolean?)
            For attempt = 1 To tries
                If attempt > 1 Then Await Task.Delay(ScanStateDelay).ConfigureAwait(False)
                Try
                    Dim response = Await _kodi.XBMC.GetInfoBooleans(New List(Of String)({"Library.IsScanningVideo"})).ConfigureAwait(False)
                    If response IsNot Nothing Then
                        logger.Trace(String.Format("[APIKodi] [{0}] IsScanningVideo: {1}", _currenthost.Label, response.IsScanningVideo.ToString))
                        Return response.IsScanningVideo
                    End If
                    logger.Trace(String.Format("[APIKodi] [{0}] IsScanningVideo: No answer from Host", _currenthost.Label))
                Catch ex As Exception
                    logger.Trace(ex, String.Format("[APIKodi] [{0}] IsScanningVideo: No answer from Host", _currenthost.Label))
                End Try
            Next
            logger.Warn(String.Format("[APIKodi] [{0}] IsScanningVideo: Kodi did not answer after {1} tries", _currenthost.Label, tries))
            Return Nothing
        End Function

        ''' <summary>
        ''' Waits until Kodi has finished its scan, but not forever. After a scan that seemed endless the next waits are short until Kodi reports the end of it.
        ''' </summary>
        ''' <returns>False if Kodi still reported a running scan at the end of the time limit, or stopped answering</returns>
        Friend Async Function WaitForScan(ByVal limit As TimeSpan) As Task(Of Boolean)
            Dim address = String.Format("{0}:{1}", _currenthost.Address, _currenthost.Port)
            SyncLock _endlessScans
                If _endlessScans.Contains(address) AndAlso limit > ScanWaitEndless Then limit = ScanWaitEndless
            End SyncLock
            Dim waited = Stopwatch.StartNew
            Dim checkedAgain As Boolean = False
            While True
                Dim scanning = Await GetScanState(ScanWaitTries).ConfigureAwait(False)
                If Not scanning.HasValue Then Return False
                If Not scanning.Value Then Exit While
                If Not checkedAgain AndAlso waited.Elapsed >= ScanWaitCrossCheck Then
                    'a Kodi that does not draw its window, for example a minimized one, repeats an old answer. The other question is not affected, because it was not asked during the scan
                    checkedAgain = True
                    If Not Await IsScanningAnything().ConfigureAwait(False) Then limit = TimeSpan.Zero
                End If
                If waited.Elapsed >= limit Then
                    SyncLock _endlessScans
                        _endlessScans.Add(address)
                    End SyncLock
                    logger.Warn(String.Format("[APIKodi] [{0}] WaitForScan | Still scanning after {1:0} seconds, going on without waiting", _currenthost.Label, waited.Elapsed.TotalSeconds))
                    Return False
                End If
                Await Task.Delay(1000).ConfigureAwait(False)
            End While
            SyncLock _endlessScans
                _endlessScans.Remove(address)
            End SyncLock
            Return True
        End Function

        ''' <summary>
        ''' Has to be asked before each scan: Kodi stops a running scan when it gets a request for another one, and does not say so
        ''' </summary>
        Friend Async Function IsScanRunning() As Task(Of Boolean)
            'a Kodi that does not draw its window may repeat an old answer to one of the questions
            Return Await IsScanningVideo().ConfigureAwait(False) AndAlso Await IsScanningAnything().ConfigureAwait(False)
        End Function

        ''' <summary>
        ''' Asks Kodi if it is scanning its video or music library
        ''' </summary>
        Private Async Function IsScanningAnything() As Task(Of Boolean)
            Try
                Dim answer = Await _kodi.XBMC.GetInfoBooleans(New List(Of String)({"Library.IsScanning"})).ConfigureAwait(False)
                Return answer Is Nothing OrElse answer.IsScanning
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return True
            End Try
        End Function

#Region "Unused code"

        ''' <summary>
        ''' Retrieve ID of KODI playlist by playlist name
        ''' </summary>
        ''' <returns>ID of playlist, -1 if error occurs</returns>
        ''' <remarks>
        ''' 2015/11/29 Cocotus - First implementation
        ''' Not used in moment but left here to pick up later when TeamKodi has fixed playlist API...
        ''' ITS A PITA! At the moment there's no API method to retrieve the playlistID directly using the playlistName
        ''' Basically I check if the wanted playlist "directory" exists, if thats the case I use the items stored in the list to query against all other playlists avalaible on Kodi.
        ''' If the contents matches then I assume its correct playlist, and return the ID of playlist
        ''' This is no way efficient, but right now there's no other solution to get playlistID by playlistname
        ''' </remarks>
        Public Async Function GetPlaylistID(ByVal PlaylistName As String) As Task(Of Integer)
            If _kodi Is Nothing Then
                logger.Error("[APIKodi] GetPlaylistID: No host initialized! Abort!")
                Return Nothing
            End If
            Try
                Dim response = Await _kodi.Files.GetDirectory("special://videoplaylists", Files.Media.files)
                logger.Trace("[APIKodi] GetPlaylistID: " & _currenthost.Label)
                If Not response Is Nothing Then
                    For Each currentplaylist In response.files
                        'file property contains path (and name of playlist), i.e. "special://profile/playlists/video/test.m3u"
                        If Not currentplaylist Is Nothing AndAlso currentplaylist.file.Contains(PlaylistName) Then
                            logger.Trace("[APIKodi] Playlist with name: " & PlaylistName & " found!")
                            'get all items of the wanted playlist
                            Dim wantedplaylistcontent = Await _kodi.Files.GetDirectory(currentplaylist.file, Files.Media.files, XBMCRPC.List.Fields.Files.AllFields)
                            'now get all playlistsIDs avalaible using playlist-API
                            Dim lstallplaylists = Await _kodi.Playlist.GetPlaylists
                            'next loop through each playlist and check if its the one we want by comparing it's content with the content of our wanted playlist
                            For Each tmpplaylist In lstallplaylists
                                If Not tmpplaylist Is Nothing Then
                                    'get all items of playlist
                                    Dim tmpplaylistcontent = Await _kodi.Playlist.GetItems(tmpplaylist.playlistid)
                                    'check if current looped playlist has same count as our wanted playlist (we use this to reduce the number of playlists we need to loop through)
                                    If Not tmpplaylistcontent Is Nothing AndAlso Not tmpplaylistcontent.items Is Nothing AndAlso tmpplaylistcontent.items.Count = wantedplaylistcontent.files.Count Then
                                        'if the both playlists don't have any items then I don't bother and return this list as the correct one
                                        Dim IsIdenticalPlaylist = True

                                        '... if there are items in playlist then check if each item in wanted list is also existing in current looped list -> if thats the case then it's the correct list!
                                        For Each tmpplaylistitem In tmpplaylistcontent.items
                                            IsIdenticalPlaylist = False
                                            For Each wantedplaylistitem In wantedplaylistcontent.files
                                                If wantedplaylistitem.file = tmpplaylistitem.AsVideoDetailsFile.file Then
                                                    IsIdenticalPlaylist = True
                                                    Exit For
                                                End If
                                            Next
                                            If IsIdenticalPlaylist = False Then
                                                Exit For
                                            End If
                                        Next
                                        'check if the current examined playlist is the wanted playlist, if so return ID
                                        If IsIdenticalPlaylist = True Then
                                            logger.Trace("[APIKodi] Playlist with name: " & PlaylistName & " has ID: " & tmpplaylist.playlistid)
                                            Return tmpplaylist.playlistid
                                        End If
                                    End If
                                End If
                            Next
                        End If
                    Next
                Else
                    logger.Error("[APIKodi] GetPlaylistID: Error during retrieving playlists! Abort!")
                End If
                Return -1

            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return -1
            End Try
        End Function

        ''' <summary>
        ''' Check host connection
        ''' </summary>
        ''' <returns>true: host is online, false:offline</returns>
        ''' <remarks>
        ''' 2015/06/30 Cocotus - First implementation
        ''' </remarks>
        Public Async Function IsValidConnection() As Task(Of Boolean)
            Try
                Dim response = Await _kodi.JSONRPC.Ping.ConfigureAwait(False)
                If response.Length = 0 Then
                    Return False
                End If
                If response(0).ToString = "" Then
                    ' Dim t = _kodi.StartNotificationListener()
                    't.ContinueWith(t2 => { NotificationsEnabled = !t2.IsFaulted; });
                    Return True
                Else
                    'Dim t = _kodi.StartNotificationListener()
                    't.ContinueWith(t2 => { NotificationsEnabled = !t2.IsFaulted; });
                    Return True
                End If
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return False
            End Try
        End Function
        ''' <summary>
        ''' UnMute Kodi host
        ''' </summary>
        ''' <returns>true: success, false: error</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Public Async Function UnMute() As Task(Of Boolean)
            Try
                Return Await _kodi.Application.SetMute(False).ConfigureAwait(False)
                'Await Refresh()
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Mute Kodi host
        ''' </summary>
        ''' <returns>true: success, false: error</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Public Async Function Mute() As Task(Of Boolean)
            Try
                Return Await _kodi.Application.SetMute(True).ConfigureAwait(False)
                'Await Refresh()
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Set volume of Kodi host
        ''' </summary>
        ''' <returns>integer: volume level, Nothing: error</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Public Async Function SetVolume(ByVal volume As Integer) As Task(Of Integer)
            Try
                Return Await _kodi.Application.SetVolume(volume).ConfigureAwait(False)
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Get JSON structure of Kodi host
        ''' </summary>
        ''' <returns>string: JSON structure, Nothing: error</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Public Async Function GetJSONHost() As Task(Of JSONRPC.IntrospectResponse)
            Try
                Dim response = Await _kodi.JSONRPC.Introspect(True, True, False).ConfigureAwait(False)
                Return response
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function
        ''' <summary>
        ''' Get basic Kodi host information
        ''' </summary>
        ''' <returns>XBMCRPC.Application.Property.Value: object which contains specific host information, Nothing: error</returns>
        ''' <remarks>
        ''' 2015/06/27 Cocotus - First implementation
        ''' </remarks>
        Public Async Function GetHostInformation() As Task(Of Application.Property.Value)
            Try
                Dim response = Await _kodi.Application.GetProperties(Application.GetProperties_properties.AllFields()).ConfigureAwait(False)
                Return response
            Catch ex As Exception
                logger.Error(ex, New StackFrame().GetMethod().Name)
                Return Nothing
            End Try
        End Function

        ' Dim ret2 = Await xbmc.VideoLibrary.GetTVShows(TVShow.AllFields())
        ' Dim ret3 = Await xbmc.VideoLibrary.SetMovieDetails(3, playcount:=10)
        ' Dim ret4 = Await xbmc.Files.PrepareDownload(ret4.movies(0).thumbnail)
        ' Dim ret5 = Await xbmc.Files.GetDirectory(ret5b.files(0).file, Media.files, Files.AllFields())
        ' Dim ret6 = Await xbmc.Files.GetDirectory("C:\Archiv\Serien1\How I met your Mother\Staffel 3", Media.video)
        ' Dim ret7 = Await xbmc.Files.GetDirectory("C:\Archiv\HD2", Media.video, Files.AllFields())
        ' Dim ret8 = Await xbmc.Files.GetDirectory("C:\Users\steve_000\Music\Amazon MP3\die ärzte\auch", Media.music, Files.AllFields())
        ' Dim ret9 = Await xbmc.Playlist.GetItems(0, properties:=All.AllFields())
        ' Dim ret10 = Await xbmc.Playlist.GetPlaylists()
        ' Dim ret11 = Await xbmc.Player.GetActivePlayers()

        'Public Async Function Refresh() As Task
        '    Dim props = Await _kodi.Application.GetProperties(New GetProperties_properties() From { _
        '        Name.muted, _
        '        Name.volume _
        '    })

        '    SetProperty(_volumeLevel, props.volume, "VolumeLevel")
        '    VolumeEnabled = Not props.muted
        'End Function

#End Region 'Unused code

#End Region 'Methods

#Region "Nested Types"

        Public Class APIVersionInfo
            Public Codename As String = String.Empty
            Public Major As Integer
            Public Minor As Integer
            Public Patch As Integer

            Public ReadOnly Property ReadingFriendly() As String
                Get
                    Return String.Format("{0} {1}.{2}.{3}", Codename, Major, Minor, Patch).Trim
                End Get
            End Property
        End Class

        Structure PathAndFilename
            Dim bSpecialHandling As Boolean
            Dim strPath As String
            Dim strFilename As String
        End Structure

        Public Class WatchedState

#Region "Properties"

            Public Property AlreadyInSync() As Boolean = False

            Public Property LastPlayed() As String = String.Empty

            Public Property PlayCount() As Integer = 0

#End Region 'Properties

        End Class

#End Region 'Nested Types

    End Class

#Region "Client JSON Communication helper (needed for listening to notification events in Kodi)"
    Friend Class PlatformServices
        Implements IPlatformServices
        'following class platformservices is needed for listening to notification events in Kodi
        'found and converted to vb.net from https://github.com/DerPate2010/Xbmc2ndScr

#Region "Fields"

        Private _socketfactory As ISocketFactory

#End Region

#Region "Constructors"

        Public Sub New()
            SocketFactoryCreate = New SocketFactory()
        End Sub

#End Region 'Constructors

#Region "Methods"

        Public Async Function GetRequestStream(request As Net.WebRequest) As Task(Of Stream)
            Try
                Return Await request.GetRequestStreamAsync().ConfigureAwait(False)
            Catch ex As Exception
                Throw ex
            End Try
        End Function

        Public Async Function GetResponse(request As Net.WebRequest) As Task(Of Net.WebResponse)
            Try
                Return Await request.GetResponseAsync().ConfigureAwait(False)
            Catch ex As Exception
                Throw ex
            End Try
        End Function

#End Region 'Methods

#Region "Properties"

        Public ReadOnly Property SocketFactory As ISocketFactory Implements IPlatformServices.SocketFactory
            Get
                Return _socketfactory
            End Get
        End Property

        Public Property SocketFactoryCreate As ISocketFactory
            Get
                Return _socketfactory
            End Get
            Private Set(value As ISocketFactory)
                _socketfactory = value
            End Set
        End Property

#End Region 'Properties

    End Class

    Friend Class SocketFactory
        Implements ISocketFactory

#Region "Fields"

#End Region 'Fields

#Region "Constructors"

#End Region 'Constructors

#Region "Methods"

        Public Function GetSocket() As ISocket Implements ISocketFactory.GetSocket
            Return New DummySocket()
        End Function

        Public Async Function ResolveHostname(hostname As String) As Task(Of String()) Implements ISocketFactory.ResolveHostname
            Return Await ResolveHostname(hostname).ConfigureAwait(False)
        End Function

#End Region 'Methods

#Region "Properties"

#End Region 'Properties

    End Class

    Friend Class DummySocket
        Implements ISocket

#Region "Fields"

        Private _socket As Net.Sockets.Socket

#End Region 'Fields

#Region "Constructors"

#End Region 'Constructors

#Region "Methods"

        Public Sub Dispose() Implements IDisposable.Dispose
        End Sub

        Public Async Function ConnectAsync(hostName As String, port As Integer) As Task Implements ISocket.ConnectAsync
            _socket = New Net.Sockets.Socket(Net.Sockets.AddressFamily.InterNetwork, Net.Sockets.SocketType.Stream, Net.Sockets.ProtocolType.Tcp)
            _socket.Connect(hostName, port)
        End Function

        Public Function GetInputStream() As Stream Implements ISocket.GetInputStream
            Return New Net.Sockets.NetworkStream(_socket)
        End Function

#End Region 'Methods

#Region "Properties"

#End Region 'Properties

    End Class

#End Region 'Client JSON Communication helper (needed for listening to notification events in Kodi)

End Namespace