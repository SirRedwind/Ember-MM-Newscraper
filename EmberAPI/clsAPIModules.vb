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

Imports System.IO
Imports System.Xml.Serialization
Imports System.Windows.Forms
Imports System.Drawing
Imports System.Threading
Imports System.Threading.Tasks
Imports NLog

Public Class ModulesManager

    Public Enum MetadataScrapeOutcome
        Success
        NoResult
        RetrievalFailed
        Cancelled
        Offline
        UnconfirmedIdentity
    End Enum

    Private Shared Function CompleteMetadataScrape(operation As String, resultCount As Integer, retrievalFailed As Boolean) As MetadataScrapeOutcome
        Dim outcome = If(resultCount > 0, MetadataScrapeOutcome.Success,
            If(retrievalFailed, MetadataScrapeOutcome.RetrievalFailed, MetadataScrapeOutcome.NoResult))
        logger.Trace("[ModulesManager] [{0}] Metadata outcome: {1}", operation, outcome)
        Return outcome
    End Function

#Region "Fields"
    Shared logger As Logger = LogManager.GetCurrentClassLogger()

    Public Shared AssemblyList As New List(Of AssemblyListItem)
    Public Shared VersionList As New List(Of VersionItem)

    ''' <summary>
    ''' Modules that could not be loaded, they are missing in all lists
    ''' </summary>
    Public ReadOnly FailedModules As New List(Of String)
    Public externalGenericModules As New List(Of _externalGenericModuleClass)
    Public externalScrapersModules_Data_Movie As New List(Of _externalScraperModuleClass_Data_Movie)
    Public externalScrapersModules_Data_MovieSet As New List(Of _externalScraperModuleClass_Data_MovieSet)
    Public externalScrapersModules_Data_TV As New List(Of _externalScraperModuleClass_Data_TV)
    Public externalScrapersModules_Image_Movie As New List(Of _externalScraperModuleClass_Image_Movie)
    Public externalScrapersModules_Image_MovieSet As New List(Of _externalScraperModuleClass_Image_MovieSet)
    Public externalScrapersModules_Image_TV As New List(Of _externalScraperModuleClass_Image_TV)
    Public externalScrapersModules_Theme_Movie As New List(Of _externalScraperModuleClass_Theme_Movie)
    Public externalScrapersModules_Theme_TV As New List(Of _externalScraperModuleClass_Theme_TV)
    Public externalScrapersModules_Trailer_Movie As New List(Of _externalScraperModuleClass_Trailer_Movie)
    Public RuntimeObjects As New EmberRuntimeObjects

    'Singleton Instace for module manager .. allways use this one
    Private Shared Singleton As ModulesManager = Nothing
    Private Shared ReadOnly MovieMetadataFetchSlots As New SemaphoreSlim(2, 2)
    Private Shared ReadOnly TVMetadataFetchSlots As New SemaphoreSlim(2, 2)

    Private moduleLocation As String = Path.Combine(Functions.AppPath, "Modules")
    ''' <summary>
    ''' Modules of older versions that stay behind if a new version is unpacked over them. They are ignored, their function is part of Ember now or gone.
    ''' </summary>
    Private Shared ReadOnly RetiredAssemblies As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        "generic.EmberCore.Extractor",
        "generic.EmberCore.Notifications",
        "generic.EmberCore.TagManager",
        "scraper.Trailer.Apple",
        "scraper.Trailer.Davestrailerpage",
        "scraper.Trailer.VideobusterDE"
    }

    Friend WithEvents bwLoadModules As New System.ComponentModel.BackgroundWorker

#End Region 'Fields

#Region "Events"

    Public Event GenericEvent(ByVal mType As Enums.ModuleEventType, ByRef _params As List(Of Object))
    Event ScraperEvent_Movie(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
    Event ScraperEvent_MovieSet(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
    Event ScraperEvent_TV(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)

#End Region 'Events

#Region "Properties"

    Public Shared ReadOnly Property Instance() As ModulesManager
        Get
            If (Singleton Is Nothing) Then
                Singleton = New ModulesManager()
            End If
            Return Singleton
        End Get
    End Property

    Public ReadOnly Property ModulesLoaded() As Boolean
        Get
            Return Not bwLoadModules.IsBusy
        End Get
    End Property
#End Region 'Properties

#Region "Methods"

    Private Sub BuildVersionList()
        VersionList.Clear()
        VersionList.Add(New VersionItem With {.AssemblyFileName = "*EmberAPP", .Name = "Ember Application", .Version = My.Application.Info.Version.ToString()})
        VersionList.Add(New VersionItem With {.AssemblyFileName = "*EmberAPI", .Name = "Ember API", .Version = Functions.EmberAPIVersion()})
        For Each _externalScraperModule As _externalScraperModuleClass_Data_Movie In externalScrapersModules_Data_Movie
            VersionList.Add(New VersionItem With {.Name = _externalScraperModule.ProcessorModule.ModuleName,
              .AssemblyFileName = _externalScraperModule.AssemblyFileName,
              .Version = _externalScraperModule.ProcessorModule.ModuleVersion})
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Data_MovieSet In externalScrapersModules_Data_MovieSet
            VersionList.Add(New VersionItem With {.Name = _externalScraperModule.ProcessorModule.ModuleName,
              .AssemblyFileName = _externalScraperModule.AssemblyFileName,
              .Version = _externalScraperModule.ProcessorModule.ModuleVersion})
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Data_TV In externalScrapersModules_Data_TV
            VersionList.Add(New VersionItem With {.Name = _externalScraperModule.ProcessorModule.ModuleName,
              .AssemblyFileName = _externalScraperModule.AssemblyFileName,
              .Version = _externalScraperModule.ProcessorModule.ModuleVersion})
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Image_Movie In externalScrapersModules_Image_Movie
            VersionList.Add(New VersionItem With {.Name = _externalScraperModule.ProcessorModule.ModuleName,
              .AssemblyFileName = _externalScraperModule.AssemblyFileName,
              .Version = _externalScraperModule.ProcessorModule.ModuleVersion})
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Image_MovieSet In externalScrapersModules_Image_MovieSet
            VersionList.Add(New VersionItem With {.Name = _externalScraperModule.ProcessorModule.ModuleName,
              .AssemblyFileName = _externalScraperModule.AssemblyFileName,
              .Version = _externalScraperModule.ProcessorModule.ModuleVersion})
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Image_TV In externalScrapersModules_Image_TV
            VersionList.Add(New VersionItem With {.Name = _externalScraperModule.ProcessorModule.ModuleName,
              .AssemblyFileName = _externalScraperModule.AssemblyFileName,
              .Version = _externalScraperModule.ProcessorModule.ModuleVersion})
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Theme_Movie In externalScrapersModules_Theme_Movie
            VersionList.Add(New VersionItem With {.Name = _externalScraperModule.ProcessorModule.ModuleName,
              .AssemblyFileName = _externalScraperModule.AssemblyFileName,
              .Version = _externalScraperModule.ProcessorModule.ModuleVersion})
        Next
        For Each _externalTVThemeScraperModule As _externalScraperModuleClass_Theme_TV In externalScrapersModules_Theme_TV
            VersionList.Add(New VersionItem With {.Name = _externalTVThemeScraperModule.ProcessorModule.ModuleName,
                    .AssemblyFileName = _externalTVThemeScraperModule.AssemblyFileName,
                    .Version = _externalTVThemeScraperModule.ProcessorModule.ModuleVersion})
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Trailer_Movie In externalScrapersModules_Trailer_Movie
            VersionList.Add(New VersionItem With {.Name = _externalScraperModule.ProcessorModule.ModuleName,
              .AssemblyFileName = _externalScraperModule.AssemblyFileName,
              .Version = _externalScraperModule.ProcessorModule.ModuleVersion})
        Next
        For Each _externalModule As _externalGenericModuleClass In externalGenericModules
            VersionList.Add(New VersionItem With {.Name = _externalModule.ProcessorModule.ModuleName,
              .AssemblyFileName = _externalModule.AssemblyFileName,
              .Version = _externalModule.ProcessorModule.ModuleVersion})
        Next
    End Sub

    Private Sub bwLoadModules_DoWork(ByVal sender As Object, ByVal e As System.ComponentModel.DoWorkEventArgs) Handles bwLoadModules.DoWork
        LoadModules()
    End Sub

    Private Sub bwLoadModules_RunWorkerCompleted(ByVal sender As Object, ByVal e As System.ComponentModel.RunWorkerCompletedEventArgs) Handles bwLoadModules.RunWorkerCompleted
        If e.Error IsNot Nothing Then logger.Error(e.Error, "[ModulesManager] [LoadModules]")
        BuildVersionList()
    End Sub

    Public Function GetMovieCollectionID(ByVal imdbIdOrTmdbId As String, Optional cancellationPending As Func(Of Boolean) = Nothing) As Integer
        Dim TMDbCollectionId As Integer = -1

        While Not ModulesLoaded
            Application.DoEvents()
        End While

        If Not String.IsNullOrEmpty(imdbIdOrTmdbId) Then
            Dim ret As Interfaces.ModuleResult
            For Each _externalScraperModuleClass_Data As _externalScraperModuleClass_Data_MovieSet In externalScrapersModules_Data_MovieSet.Where(Function(e) e.ProcessorModule.ModuleName = "TMDB_Data")
                Dim provider = _externalScraperModuleClass_Data.ProcessorModule
                Dim found = CancellableWait.Run(
                    Function()
                        Dim collectionId As Integer = -1
                        Return (Result:=provider.GetTMDbCollectionId(imdbIdOrTmdbId, collectionId), Id:=collectionId)
                    End Function, cancellationPending)
                ret = found.Result
                TMDbCollectionId = found.Id
                If ret.breakChain Then Exit For
            Next
        End If
        Return TMDbCollectionId
    End Function

    Public Function GetMovieCollectionLookup() As Interfaces.MovieCollectionLookup
        While Not ModulesLoaded
            Application.DoEvents()
        End While
        Return externalScrapersModules_Data_MovieSet.Select(Function(f) TryCast(f.ProcessorModule, Interfaces.MovieCollectionLookup)).FirstOrDefault(Function(f) f IsNot Nothing)
    End Function

    Function GetMovieStudio(ByRef DBMovie As Database.DBElement) As List(Of String)
        Dim ret As Interfaces.ModuleResult
        Dim sStudio As New List(Of String)
        While Not ModulesLoaded
            Application.DoEvents()
        End While
        For Each _externalScraperModule As _externalScraperModuleClass_Data_Movie In externalScrapersModules_Data_Movie.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
            Try
                ret = _externalScraperModule.ProcessorModule.GetMovieStudio(DBMovie, sStudio)
            Catch ex As Exception
            End Try
            If ret.breakChain Then Exit For
        Next
        sStudio = sStudio.Distinct().ToList() 'remove double entries
        Return sStudio
    End Function

    Public Function GetMovieTMDbIdByIMDbId(ByRef imdbId As String) As Integer
        Return GetMovieTMDbIdByIMDbId(imdbId, Nothing)
    End Function

    Public Function GetMovieTMDbIdByIMDbId(ByRef imdbId As String, cancellationPending As Func(Of Boolean)) As Integer
        Dim iTMDbId As Integer = -1

        While Not ModulesLoaded
            If If(cancellationPending?.Invoke(), False) Then Throw New OperationCanceledException()
            Application.DoEvents()
        End While

        If Not String.IsNullOrEmpty(imdbId) Then
            Dim ret As Interfaces.ModuleResult
            For Each _externalScraperModuleClass_Data As _externalScraperModuleClass_Data_Movie In externalScrapersModules_Data_Movie.Where(Function(e) e.ProcessorModule.ModuleName = "TMDB_Data")
                If If(cancellationPending?.Invoke(), False) Then Throw New OperationCanceledException()
                Dim cancellable = TryCast(_externalScraperModuleClass_Data.ProcessorModule, Interfaces.CancellableMovieIdLookup)
                ret = If(cancellable IsNot Nothing AndAlso cancellationPending IsNot Nothing,
                         cancellable.GetTMDbIdByIMDbId(imdbId, iTMDbId, cancellationPending),
                         _externalScraperModuleClass_Data.ProcessorModule.GetTMDbIdByIMDbId(imdbId, iTMDbId))
                If ret.breakChain Then Exit For
            Next
        End If
        Return iTMDbId
    End Function

    Public Sub GetVersions()
        Dim dlgVersions As New dlgVersions
        Dim li As ListViewItem
        While Not ModulesLoaded
            Application.DoEvents()
        End While
        For Each v As VersionItem In VersionList
            li = dlgVersions.lstVersions.Items.Add(v.Name)
            li.SubItems.Add(v.Version)
        Next
        dlgVersions.ShowDialog()
    End Sub

    Public Sub Handler_ScraperEvent_Movie(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
        RaiseEvent ScraperEvent_Movie(eType, Parameter)
    End Sub

    Public Sub Handler_ScraperEvent_MovieSet(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
        RaiseEvent ScraperEvent_MovieSet(eType, Parameter)
    End Sub

    Public Sub Handler_ScraperEvent_TV(ByVal eType As Enums.ScraperEventType, ByVal Parameter As Object)
        RaiseEvent ScraperEvent_TV(eType, Parameter)
    End Sub

    Public Sub LoadAllModules()
        bwLoadModules.RunWorkerAsync()
    End Sub

    ''' <summary>
    ''' A module that can not be loaded must not keep the other modules from being loaded
    ''' </summary>
    Private Function GetLoadableTypes(ByVal item As AssemblyListItem) As Type()
        Try
            Return item.Assembly.GetTypes
        Catch ex As Reflection.ReflectionTypeLoadException
            AddFailedModule(item.AssemblyName, If(ex.LoaderExceptions.FirstOrDefault(), ex))
            Return New Type() {}
        End Try
    End Function

    Private Sub AddFailedModule(ByVal name As String, ByVal ex As Exception)
        logger.Error(ex, String.Format("[ModulesManager] [LoadModules] Module ""{0}"" could not be loaded", name))
        If Not FailedModules.Contains(name, StringComparer.OrdinalIgnoreCase) Then FailedModules.Add(name)
    End Sub

    Private Sub RemoveModule(ByVal moduleType As Type)
        externalGenericModules.RemoveAll(Function(m) m.ProcessorModule.GetType Is moduleType)
        externalScrapersModules_Data_Movie.RemoveAll(Function(m) m.ProcessorModule.GetType Is moduleType)
        externalScrapersModules_Data_MovieSet.RemoveAll(Function(m) m.ProcessorModule.GetType Is moduleType)
        externalScrapersModules_Data_TV.RemoveAll(Function(m) m.ProcessorModule.GetType Is moduleType)
        externalScrapersModules_Image_Movie.RemoveAll(Function(m) m.ProcessorModule.GetType Is moduleType)
        externalScrapersModules_Image_MovieSet.RemoveAll(Function(m) m.ProcessorModule.GetType Is moduleType)
        externalScrapersModules_Image_TV.RemoveAll(Function(m) m.ProcessorModule.GetType Is moduleType)
        externalScrapersModules_Theme_Movie.RemoveAll(Function(m) m.ProcessorModule.GetType Is moduleType)
        externalScrapersModules_Theme_TV.RemoveAll(Function(m) m.ProcessorModule.GetType Is moduleType)
        externalScrapersModules_Trailer_Movie.RemoveAll(Function(m) m.ProcessorModule.GetType Is moduleType)
    End Sub

    Public Sub LoadModules()
        Dim DataScraperAnyEnabled_Movie As Boolean = False
        Dim DataScraperAnyEnabled_MovieSet As Boolean = False
        Dim DataScraperAnyEnabled_TV As Boolean = False
        Dim DataScraperFound_Movie As Boolean = False
        Dim DataScraperFound_MovieSet As Boolean = False
        Dim DataScraperFound_TV As Boolean = False
        Dim ImageScraperAnyEnabled_Movie As Boolean = False
        Dim ImageScraperAnyEnabled_MovieSet As Boolean = False
        Dim ImageScraperAnyEnabled_TV As Boolean = False
        Dim ImageScraperFound_Movie As Boolean = False
        Dim ImageScraperFound_MovieSet As Boolean = False
        Dim ImageScraperFound_TV As Boolean = False
        Dim ThemeScraperAnyEnabled_Movie As Boolean = False
        Dim ThemeScraperAnyEnabled_TV As Boolean = False
        Dim ThemeScraperFound_Movie As Boolean = False
        Dim ThemeScraperFound_TV As Boolean = False
        Dim TrailerScraperAnyEnabled_Movie As Boolean = False
        Dim TrailerScraperFound_Movie As Boolean = False

        logger.Trace("[ModulesManager] [LoadModules] [Start]")

        If Directory.Exists(moduleLocation) Then
            'add each .dll file to AssemblyList
            For Each inDir In Directory.GetDirectories(moduleLocation)
                If RetiredAssemblies.Contains(Path.GetFileName(inDir)) Then Continue For
                For Each inFile As String In Directory.GetFiles(inDir, "*.dll")
                    If RetiredAssemblies.Contains(Path.GetFileNameWithoutExtension(inFile)) Then Continue For
                    Dim nAssembly As Reflection.Assembly
                    Try
                        nAssembly = Reflection.Assembly.LoadFile(inFile)
                    Catch ex As Exception
                        AddFailedModule(Path.GetFileNameWithoutExtension(inFile), ex)
                        Continue For
                    End Try
                    Dim identity = nAssembly.GetName()
                    If RetiredAssemblies.Contains(identity.Name) Then Continue For
                    AssemblyList.Add(New AssemblyListItem With {.Assembly = nAssembly, .AssemblyName = identity.Name, .AssemblyVersion = identity.Version})
                Next
            Next

            For Each tAssemblyItem As AssemblyListItem In AssemblyList
                'every module uses the interfaces of EmberAPI, the other files are libraries
                If Not tAssemblyItem.Assembly.GetReferencedAssemblies().Any(Function(f) f.Name = "EmberAPI") Then Continue For
                'Loop through each of the assemeblies type
                For Each fileType As Type In GetLoadableTypes(tAssemblyItem)
                    Try
                        Dim fType As Type = fileType.GetInterface("GenericModule")
                        If Not fType Is Nothing Then
                            Dim ProcessorModule As Interfaces.GenericModule 'Object
                            ProcessorModule = CType(Activator.CreateInstance(fileType), Interfaces.GenericModule)

                            Dim GenericModule As New _externalGenericModuleClass
                            GenericModule.ProcessorModule = ProcessorModule
                            GenericModule.AssemblyName = tAssemblyItem.AssemblyName
                            GenericModule.AssemblyFileName = tAssemblyItem.Assembly.ManifestModule.Name
                            GenericModule.Type = ProcessorModule.ModuleType
                            externalGenericModules.Add(GenericModule)

                            GenericModule.ProcessorModule.Init(GenericModule.AssemblyName, GenericModule.AssemblyFileName)

                            Dim bFound As Boolean = False
                            For Each i In Master.eSettings.EmberModules
                                If i.AssemblyName = GenericModule.AssemblyName Then
                                    GenericModule.ProcessorModule.Enabled = i.GenericEnabled
                                    bFound = True
                                End If
                            Next

                            'Enable all Core Modules by default if no setting was found
                            If Not bFound AndAlso GenericModule.AssemblyFileName.Contains("generic.EmberCore") Then
                                GenericModule.ProcessorModule.Enabled = True
                            End If
                            AddHandler ProcessorModule.GenericEvent, AddressOf GenericRunCallBack
                        End If

                        fType = fileType.GetInterface("ScraperModule_Data_Movie")
                        If Not fType Is Nothing Then
                            Dim ProcessorModule As Interfaces.ScraperModule_Data_Movie
                            ProcessorModule = CType(Activator.CreateInstance(fileType), Interfaces.ScraperModule_Data_Movie)

                            Dim ScraperModule As New _externalScraperModuleClass_Data_Movie
                            ScraperModule.ProcessorModule = ProcessorModule
                            ScraperModule.AssemblyName = tAssemblyItem.AssemblyName
                            ScraperModule.AssemblyFileName = tAssemblyItem.Assembly.ManifestModule.Name
                            externalScrapersModules_Data_Movie.Add(ScraperModule)

                            logger.Trace(String.Concat("[ModulesManager] [LoadModules] Scraper Added: ", ScraperModule.AssemblyName, "_", ScraperModule.ContentType))

                            ScraperModule.ProcessorModule.Init(ScraperModule.AssemblyName)

                            For Each i As _XMLEmberModuleClass In Master.eSettings.EmberModules.Where(Function(f) f.AssemblyName = ScraperModule.AssemblyName AndAlso
                                                                                                              f.ContentType = Enums.ContentType.Movie)
                                ScraperModule.ProcessorModule.ScraperEnabled = i.ModuleEnabled
                                DataScraperAnyEnabled_Movie = DataScraperAnyEnabled_Movie OrElse i.ModuleEnabled
                                ScraperModule.ModuleOrder = i.ModuleOrder
                                DataScraperFound_Movie = True
                            Next
                            If Not DataScraperFound_Movie Then
                                ScraperModule.ModuleOrder = 999
                            End If
                        End If

                        fType = fileType.GetInterface("ScraperModule_Image_Movie")
                        If Not fType Is Nothing Then
                            Dim ProcessorModule As Interfaces.ScraperModule_Image_Movie
                            ProcessorModule = CType(Activator.CreateInstance(fileType), Interfaces.ScraperModule_Image_Movie)

                            Dim ScraperModule As New _externalScraperModuleClass_Image_Movie
                            ScraperModule.ProcessorModule = ProcessorModule
                            ScraperModule.AssemblyName = tAssemblyItem.AssemblyName
                            ScraperModule.AssemblyFileName = tAssemblyItem.Assembly.ManifestModule.Name
                            externalScrapersModules_Image_Movie.Add(ScraperModule)

                            logger.Trace(String.Concat("[ModulesManager] [LoadModules] Scraper Added: ", ScraperModule.AssemblyName, "_", ScraperModule.ContentType))

                            ScraperModule.ProcessorModule.Init(ScraperModule.AssemblyName)

                            For Each i As _XMLEmberModuleClass In Master.eSettings.EmberModules.Where(Function(f) f.AssemblyName = ScraperModule.AssemblyName AndAlso
                                                                                                          f.ContentType = Enums.ContentType.Movie)
                                ScraperModule.ProcessorModule.ScraperEnabled = i.ModuleEnabled
                                ImageScraperAnyEnabled_Movie = ImageScraperAnyEnabled_Movie OrElse i.ModuleEnabled
                                ScraperModule.ModuleOrder = i.ModuleOrder
                                ImageScraperFound_Movie = True
                            Next
                            If Not ImageScraperFound_Movie Then
                                ScraperModule.ModuleOrder = 999
                            End If
                        End If

                        fType = fileType.GetInterface("ScraperModule_Trailer_Movie")
                        If Not fType Is Nothing Then
                            Dim ProcessorModule As Interfaces.ScraperModule_Trailer_Movie
                            ProcessorModule = CType(Activator.CreateInstance(fileType), Interfaces.ScraperModule_Trailer_Movie)

                            Dim ScraperModule As New _externalScraperModuleClass_Trailer_Movie
                            ScraperModule.ProcessorModule = ProcessorModule
                            ScraperModule.AssemblyName = tAssemblyItem.AssemblyName
                            ScraperModule.AssemblyFileName = tAssemblyItem.Assembly.ManifestModule.Name
                            externalScrapersModules_Trailer_Movie.Add(ScraperModule)

                            logger.Trace(String.Concat("[ModulesManager] [LoadModules] Scraper Added: ", ScraperModule.AssemblyName, "_", ScraperModule.ContentType))

                            ScraperModule.ProcessorModule.Init(ScraperModule.AssemblyName)

                            For Each i As _XMLEmberModuleClass In Master.eSettings.EmberModules.Where(Function(f) f.AssemblyName = ScraperModule.AssemblyName AndAlso
                                                                                                      f.ContentType = Enums.ContentType.Movie)
                                ScraperModule.ProcessorModule.ScraperEnabled = i.ModuleEnabled
                                TrailerScraperAnyEnabled_Movie = TrailerScraperAnyEnabled_Movie OrElse i.ModuleEnabled
                                ScraperModule.ModuleOrder = i.ModuleOrder
                                TrailerScraperFound_Movie = True
                            Next
                            If Not TrailerScraperFound_Movie Then
                                ScraperModule.ModuleOrder = 999
                            End If
                        End If

                        fType = fileType.GetInterface("ScraperModule_Theme_Movie")
                        If Not fType Is Nothing Then
                            Dim ProcessorModule As Interfaces.ScraperModule_Theme_Movie
                            ProcessorModule = CType(Activator.CreateInstance(fileType), Interfaces.ScraperModule_Theme_Movie)

                            Dim ScraperModule As New _externalScraperModuleClass_Theme_Movie
                            ScraperModule.ProcessorModule = ProcessorModule
                            ScraperModule.AssemblyName = tAssemblyItem.AssemblyName
                            ScraperModule.AssemblyFileName = tAssemblyItem.Assembly.ManifestModule.Name
                            externalScrapersModules_Theme_Movie.Add(ScraperModule)

                            logger.Trace(String.Concat("[ModulesManager] [LoadModules] Scraper Added: ", ScraperModule.AssemblyName, "_", ScraperModule.ContentType))

                            ScraperModule.ProcessorModule.Init(ScraperModule.AssemblyName)

                            For Each i As _XMLEmberModuleClass In Master.eSettings.EmberModules.Where(Function(f) f.AssemblyName = ScraperModule.AssemblyName AndAlso
                                                                                              f.ContentType = Enums.ContentType.Movie)
                                ScraperModule.ProcessorModule.ScraperEnabled = i.ModuleEnabled
                                ThemeScraperAnyEnabled_Movie = ThemeScraperAnyEnabled_Movie OrElse i.ModuleEnabled
                                ScraperModule.ModuleOrder = i.ModuleOrder
                                ThemeScraperFound_Movie = True
                            Next
                            If Not ThemeScraperFound_Movie Then
                                ScraperModule.ModuleOrder = 999
                            End If
                        End If

                        fType = fileType.GetInterface("ScraperModule_Data_MovieSet")
                        If Not fType Is Nothing Then
                            Dim ProcessorModule As Interfaces.ScraperModule_Data_MovieSet
                            ProcessorModule = CType(Activator.CreateInstance(fileType), Interfaces.ScraperModule_Data_MovieSet)

                            Dim ScraperModule As New _externalScraperModuleClass_Data_MovieSet
                            ScraperModule.ProcessorModule = ProcessorModule
                            ScraperModule.AssemblyName = tAssemblyItem.AssemblyName
                            ScraperModule.AssemblyFileName = tAssemblyItem.Assembly.ManifestModule.Name
                            externalScrapersModules_Data_MovieSet.Add(ScraperModule)

                            logger.Trace(String.Concat("[ModulesManager] [LoadModules] Scraper Added: ", ScraperModule.AssemblyName, "_", ScraperModule.ContentType))

                            ScraperModule.ProcessorModule.Init(ScraperModule.AssemblyName)

                            For Each i As _XMLEmberModuleClass In Master.eSettings.EmberModules.Where(Function(f) f.AssemblyName = ScraperModule.AssemblyName AndAlso
                                                                                                          f.ContentType = Enums.ContentType.MovieSet)
                                ScraperModule.ProcessorModule.ScraperEnabled = i.ModuleEnabled
                                DataScraperAnyEnabled_MovieSet = DataScraperAnyEnabled_MovieSet OrElse i.ModuleEnabled
                                ScraperModule.ModuleOrder = i.ModuleOrder
                                DataScraperFound_MovieSet = True
                            Next
                            If Not DataScraperFound_MovieSet Then
                                ScraperModule.ModuleOrder = 999
                            End If
                        End If

                        fType = fileType.GetInterface("ScraperModule_Image_MovieSet")
                        If Not fType Is Nothing Then
                            Dim ProcessorModule As Interfaces.ScraperModule_Image_MovieSet
                            ProcessorModule = CType(Activator.CreateInstance(fileType), Interfaces.ScraperModule_Image_MovieSet)

                            Dim ScraperModule As New _externalScraperModuleClass_Image_MovieSet
                            ScraperModule.ProcessorModule = ProcessorModule
                            ScraperModule.AssemblyName = tAssemblyItem.AssemblyName
                            ScraperModule.AssemblyFileName = tAssemblyItem.Assembly.ManifestModule.Name
                            externalScrapersModules_Image_MovieSet.Add(ScraperModule)

                            logger.Trace(String.Concat("[ModulesManager] [LoadModules] Scraper Added: ", ScraperModule.AssemblyName, "_", ScraperModule.ContentType))

                            ScraperModule.ProcessorModule.Init(ScraperModule.AssemblyName)

                            For Each i As _XMLEmberModuleClass In Master.eSettings.EmberModules.Where(Function(f) f.AssemblyName = ScraperModule.AssemblyName AndAlso
                                                                                                      f.ContentType = Enums.ContentType.MovieSet)
                                ScraperModule.ProcessorModule.ScraperEnabled = i.ModuleEnabled
                                ImageScraperAnyEnabled_MovieSet = ImageScraperAnyEnabled_MovieSet OrElse i.ModuleEnabled
                                ScraperModule.ModuleOrder = i.ModuleOrder
                                ImageScraperFound_MovieSet = True
                            Next
                            If Not ImageScraperFound_MovieSet Then
                                ScraperModule.ModuleOrder = 999
                            End If
                        End If

                        fType = fileType.GetInterface("ScraperModule_Data_TV")
                        If Not fType Is Nothing Then
                            Dim ProcessorModule As Interfaces.ScraperModule_Data_TV
                            ProcessorModule = CType(Activator.CreateInstance(fileType), Interfaces.ScraperModule_Data_TV)

                            Dim ScraperModule As New _externalScraperModuleClass_Data_TV
                            ScraperModule.ProcessorModule = ProcessorModule
                            ScraperModule.AssemblyName = tAssemblyItem.AssemblyName
                            ScraperModule.AssemblyFileName = tAssemblyItem.Assembly.ManifestModule.Name
                            externalScrapersModules_Data_TV.Add(ScraperModule)

                            logger.Trace(String.Concat("[ModulesManager] [LoadModules] Scraper Added: ", ScraperModule.AssemblyName, "_", ScraperModule.ContentType))

                            ScraperModule.ProcessorModule.Init(ScraperModule.AssemblyName)

                            For Each i As _XMLEmberModuleClass In Master.eSettings.EmberModules.Where(Function(f) f.AssemblyName = ScraperModule.AssemblyName AndAlso
                                                                                                          f.ContentType = Enums.ContentType.TV)
                                ScraperModule.ProcessorModule.ScraperEnabled = i.ModuleEnabled
                                DataScraperAnyEnabled_TV = DataScraperAnyEnabled_TV OrElse i.ModuleEnabled
                                ScraperModule.ModuleOrder = i.ModuleOrder
                                DataScraperFound_TV = True
                            Next
                            If Not DataScraperFound_TV Then
                                ScraperModule.ModuleOrder = 999
                            End If
                        End If

                        fType = fileType.GetInterface("ScraperModule_Image_TV")
                        If Not fType Is Nothing Then
                            Dim ProcessorModule As Interfaces.ScraperModule_Image_TV
                            ProcessorModule = CType(Activator.CreateInstance(fileType), Interfaces.ScraperModule_Image_TV)

                            Dim ScraperModule As New _externalScraperModuleClass_Image_TV
                            ScraperModule.ProcessorModule = ProcessorModule
                            ScraperModule.AssemblyName = tAssemblyItem.AssemblyName
                            ScraperModule.AssemblyFileName = tAssemblyItem.Assembly.ManifestModule.Name
                            externalScrapersModules_Image_TV.Add(ScraperModule)

                            logger.Trace(String.Concat("[ModulesManager] [LoadModules] Scraper Added: ", ScraperModule.AssemblyName, "_", ScraperModule.ContentType))

                            ScraperModule.ProcessorModule.Init(ScraperModule.AssemblyName)

                            For Each i As _XMLEmberModuleClass In Master.eSettings.EmberModules.Where(Function(f) f.AssemblyName = ScraperModule.AssemblyName AndAlso
                                                                                                          f.ContentType = Enums.ContentType.TV)
                                ScraperModule.ProcessorModule.ScraperEnabled = i.ModuleEnabled
                                ImageScraperAnyEnabled_TV = ImageScraperAnyEnabled_TV OrElse i.ModuleEnabled
                                ScraperModule.ModuleOrder = i.ModuleOrder
                                ImageScraperFound_TV = True
                            Next
                            If Not ImageScraperFound_TV Then
                                ScraperModule.ModuleOrder = 999
                            End If
                        End If

                        fType = fileType.GetInterface("ScraperModule_Theme_TV")
                        If Not fType Is Nothing Then
                            Dim ProcessorModule As Interfaces.ScraperModule_Theme_TV
                            ProcessorModule = CType(Activator.CreateInstance(fileType), Interfaces.ScraperModule_Theme_TV)

                            Dim ScraperModule As New _externalScraperModuleClass_Theme_TV
                            ScraperModule.ProcessorModule = ProcessorModule
                            ScraperModule.AssemblyName = tAssemblyItem.AssemblyName
                            ScraperModule.AssemblyFileName = tAssemblyItem.Assembly.ManifestModule.Name
                            externalScrapersModules_Theme_TV.Add(ScraperModule)

                            logger.Trace(String.Concat("[ModulesManager] [LoadModules] Scraper Added: ", ScraperModule.AssemblyName, "_", ScraperModule.ContentType))

                            ScraperModule.ProcessorModule.Init(ScraperModule.AssemblyName)

                            For Each i As _XMLEmberModuleClass In Master.eSettings.EmberModules.Where(Function(f) f.AssemblyName = ScraperModule.AssemblyName)
                                ScraperModule.ProcessorModule.ScraperEnabled = i.ModuleEnabled
                                ThemeScraperAnyEnabled_TV = ThemeScraperAnyEnabled_TV OrElse i.ModuleEnabled
                                ScraperModule.ModuleOrder = i.ModuleOrder
                                ThemeScraperFound_TV = True
                            Next
                            If Not ThemeScraperFound_TV Then
                                ScraperModule.ModuleOrder = 999
                            End If
                        End If
                    Catch ex As Exception
                        AddFailedModule(tAssemblyItem.AssemblyName, ex)
                        RemoveModule(fileType)
                    End Try
                Next
            Next

            'Modules ordering
            Dim c As Integer = 0
            For Each ext As _externalGenericModuleClass In externalGenericModules.OrderBy(Function(f) f.ModuleOrder)
                ext.ModuleOrder = c
                c += 1
            Next
            c = 0
            For Each ext As _externalScraperModuleClass_Data_Movie In externalScrapersModules_Data_Movie.OrderBy(Function(f) f.ModuleOrder)
                ext.ModuleOrder = c
                c += 1
            Next
            c = 0
            For Each ext As _externalScraperModuleClass_Image_Movie In externalScrapersModules_Image_Movie.OrderBy(Function(f) f.ModuleOrder)
                ext.ModuleOrder = c
                c += 1
            Next
            c = 0
            For Each ext As _externalScraperModuleClass_Theme_Movie In externalScrapersModules_Theme_Movie.OrderBy(Function(f) f.ModuleOrder)
                ext.ModuleOrder = c
                c += 1
            Next
            c = 0
            For Each ext As _externalScraperModuleClass_Trailer_Movie In externalScrapersModules_Trailer_Movie.OrderBy(Function(f) f.ModuleOrder)
                ext.ModuleOrder = c
                c += 1
            Next
            c = 0
            For Each ext As _externalScraperModuleClass_Data_MovieSet In externalScrapersModules_Data_MovieSet.OrderBy(Function(f) f.ModuleOrder)
                ext.ModuleOrder = c
                c += 1
            Next
            c = 0
            For Each ext As _externalScraperModuleClass_Image_MovieSet In externalScrapersModules_Image_MovieSet.OrderBy(Function(f) f.ModuleOrder)
                ext.ModuleOrder = c
                c += 1
            Next
            c = 0
            For Each ext As _externalScraperModuleClass_Data_TV In externalScrapersModules_Data_TV.OrderBy(Function(f) f.ModuleOrder)
                ext.ModuleOrder = c
                c += 1
            Next
            c = 0
            For Each ext As _externalScraperModuleClass_Image_TV In externalScrapersModules_Image_TV.OrderBy(Function(f) f.ModuleOrder)
                ext.ModuleOrder = c
                c += 1
            Next
            c = 0
            For Each ext As _externalScraperModuleClass_Theme_TV In externalScrapersModules_Theme_TV.OrderBy(Function(f) f.ModuleOrder)
                ext.ModuleOrder = c
                c += 1
            Next

            'Enable default Modules
            If Not DataScraperAnyEnabled_Movie AndAlso Not DataScraperFound_Movie Then
                SetScraperEnable_Data_Movie("scraper.Data.TMDB", True)
            End If
            If Not ImageScraperAnyEnabled_Movie AndAlso Not ImageScraperFound_Movie Then
                SetScraperEnable_Image_Movie("scraper.Image.FanartTV", True)
                SetScraperEnable_Image_Movie("scraper.Image.TMDB", True)
            End If
            If Not ThemeScraperAnyEnabled_Movie AndAlso Not ThemeScraperFound_Movie Then
                SetScraperEnable_Theme_Movie("scraper.Theme.TelevisionTunes", True)
            End If
            If Not TrailerScraperAnyEnabled_Movie AndAlso Not TrailerScraperFound_Movie AndAlso
                Not Master.eSettings.EmberModules.Any(Function(item) item.ContentType = Enums.ContentType.Movie AndAlso
                                                                     RetiredAssemblies.Contains(item.AssemblyName)) Then
                SetScraperEnable_Trailer_Movie("scraper.Trailer.TMDB", True)
            End If
            If Not DataScraperAnyEnabled_MovieSet AndAlso Not DataScraperFound_MovieSet Then
                SetScraperEnable_Data_MovieSet("scraper.Data.TMDB", True)
            End If
            If Not ImageScraperAnyEnabled_MovieSet AndAlso Not ImageScraperFound_MovieSet Then
                SetScraperEnable_Image_MovieSet("scraper.Image.FanartTV", True)
                SetScraperEnable_Image_MovieSet("scraper.Image.TMDB", True)
            End If
            If Not DataScraperAnyEnabled_TV AndAlso Not DataScraperFound_TV Then
                SetScraperEnable_Data_TV("scraper.Data.TVDB", True)
            End If
            If Not ImageScraperAnyEnabled_TV AndAlso Not ImageScraperFound_TV Then
                SetScraperEnable_Image_TV("scraper.Image.FanartTV", True)
                SetScraperEnable_Image_TV("scraper.Image.TMDB", True)
                SetScraperEnable_Image_TV("scraper.Image.TVDB", True)
            End If
            If Not ThemeScraperAnyEnabled_TV AndAlso Not ThemeScraperFound_TV Then
                SetScraperEnable_Theme_TV("scraper.TelevisionTunes.Theme", True)
            End If
        End If

        logger.Trace("[ModulesManager] [LoadModules] [Done]")
    End Sub

    Function QueryAnyGenericIsBusy() As Boolean
        While Not ModulesLoaded
            Application.DoEvents()
        End While

        Dim modules As IEnumerable(Of _externalGenericModuleClass) = externalGenericModules.Where(Function(e) e.ProcessorModule.IsBusy)
        If modules.Count() > 0 Then
            Return True
        Else
            Return False
        End If
    End Function

    Function QueryScraperCapabilities_Image_Movie(ByVal externalScraperModule As _externalScraperModuleClass_Image_Movie, ByVal ScrapeModifiers As Structures.ScrapeModifiers) As Boolean
        While Not ModulesLoaded
            Application.DoEvents()
        End While

        If ScrapeModifiers.MainBanner AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainBanner) Then Return True
        If ScrapeModifiers.MainClearArt AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainClearArt) Then Return True
        If ScrapeModifiers.MainClearLogo AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainClearLogo) Then Return True
        If ScrapeModifiers.MainDiscArt AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainDiscArt) Then Return True
        If ScrapeModifiers.MainExtrafanarts AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainFanart) Then Return True
        If ScrapeModifiers.MainExtrathumbs AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainFanart) Then Return True
        If ScrapeModifiers.MainFanart AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainFanart) Then Return True
        If ScrapeModifiers.MainKeyart AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainPoster) Then Return True
        If ScrapeModifiers.MainLandscape AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainLandscape) Then Return True
        If ScrapeModifiers.MainPoster AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainPoster) Then Return True

        Return False
    End Function

    Function QueryScraperCapabilities_Image_Movie(ByVal externalScraperModule As _externalScraperModuleClass_Image_Movie, ByVal ImageType As Enums.ModifierType) As Boolean
        While Not ModulesLoaded
            Application.DoEvents()
        End While

        Select Case ImageType
            Case Enums.ModifierType.MainExtrafanarts
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainFanart)
            Case Enums.ModifierType.MainExtrathumbs
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainFanart)
            Case Enums.ModifierType.MainKeyart
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainPoster)
            Case Else
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(ImageType)
        End Select

        Return False
    End Function

    Function QueryScraperCapabilities_Image_MovieSet(ByVal externalScraperModule As _externalScraperModuleClass_Image_MovieSet, ByVal ScrapeModifiers As Structures.ScrapeModifiers) As Boolean
        While Not ModulesLoaded
            Application.DoEvents()
        End While

        If ScrapeModifiers.MainBanner AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainBanner) Then Return True
        If ScrapeModifiers.MainClearArt AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainClearArt) Then Return True
        If ScrapeModifiers.MainClearLogo AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainClearLogo) Then Return True
        If ScrapeModifiers.MainDiscArt AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainDiscArt) Then Return True
        If ScrapeModifiers.MainFanart AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainFanart) Then Return True
        If ScrapeModifiers.MainKeyart AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainPoster) Then Return True
        If ScrapeModifiers.MainLandscape AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainLandscape) Then Return True
        If ScrapeModifiers.MainPoster AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainPoster) Then Return True

        Return False
    End Function

    Function QueryScraperCapabilities_Image_MovieSet(ByVal externalScraperModule As _externalScraperModuleClass_Image_MovieSet, ByVal ImageType As Enums.ModifierType) As Boolean
        While Not ModulesLoaded
            Application.DoEvents()
        End While

        Select Case ImageType
            Case Enums.ModifierType.MainKeyart
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainPoster)
            Case Else
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(ImageType)
        End Select

        Return False
    End Function

    Function QueryScraperCapabilities_Image_TV(ByVal externalScraperModule As _externalScraperModuleClass_Image_TV, ByVal ScrapeModifiers As Structures.ScrapeModifiers) As Boolean
        While Not ModulesLoaded
            Application.DoEvents()
        End While

        If ScrapeModifiers.EpisodeFanart AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.EpisodeFanart) Then Return True
        If ScrapeModifiers.EpisodePoster AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.EpisodePoster) Then Return True
        If ScrapeModifiers.MainBanner AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainBanner) Then Return True
        If ScrapeModifiers.MainCharacterArt AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainCharacterArt) Then Return True
        If ScrapeModifiers.MainClearArt AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainClearArt) Then Return True
        If ScrapeModifiers.MainClearLogo AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainClearLogo) Then Return True
        If ScrapeModifiers.MainFanart AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainFanart) Then Return True
        If ScrapeModifiers.MainKeyart AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainPoster) Then Return True
        If ScrapeModifiers.MainLandscape AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainLandscape) Then Return True
        If ScrapeModifiers.MainPoster AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainPoster) Then Return True
        If ScrapeModifiers.SeasonBanner AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.SeasonBanner) Then Return True
        If ScrapeModifiers.SeasonFanart AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.SeasonFanart) Then Return True
        If ScrapeModifiers.SeasonLandscape AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.SeasonLandscape) Then Return True
        If ScrapeModifiers.SeasonPoster AndAlso externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.SeasonPoster) Then Return True

        Return False
    End Function

    Function QueryScraperCapabilities_Image_TV(ByVal externalScraperModule As _externalScraperModuleClass_Image_TV, ByVal ImageType As Enums.ModifierType) As Boolean
        While Not ModulesLoaded
            Application.DoEvents()
        End While

        Select Case ImageType
            Case Enums.ModifierType.AllSeasonsBanner
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainBanner) OrElse
                    externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.SeasonBanner)
            Case Enums.ModifierType.AllSeasonsFanart
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainFanart) OrElse
                    externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.SeasonFanart)
            Case Enums.ModifierType.AllSeasonsLandscape
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainLandscape) OrElse
                    externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.SeasonLandscape)
            Case Enums.ModifierType.AllSeasonsPoster
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainPoster) OrElse
                    externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.SeasonPoster)
            Case Enums.ModifierType.EpisodeFanart
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainFanart) OrElse
                    externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.EpisodeFanart)
            Case Enums.ModifierType.MainExtrafanarts
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainFanart)
            Case Enums.ModifierType.MainKeyart
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainPoster)
            Case Enums.ModifierType.SeasonFanart
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.MainFanart) OrElse
                    externalScraperModule.ProcessorModule.QueryScraperCapabilities(Enums.ModifierType.SeasonFanart)
            Case Else
                Return externalScraperModule.ProcessorModule.QueryScraperCapabilities(ImageType)
        End Select

        Return False
    End Function
    ''' <summary>
    ''' Calls all the generic modules of the supplied type (if one is defined), passing the supplied _params.
    ''' The module will do its task and return any expected results in the _refparams.
    ''' </summary>
    ''' <param name="mType">The <c>Enums.ModuleEventType</c> of module to execute.</param>
    ''' <param name="_params">Parameters to pass to the module</param>
    ''' <param name="_singleobjekt"><c>Object</c> representing the module's result (if relevant)</param>
    ''' <param name="RunOnlyOne">If <c>True</c>, allow only one module to perform the required task.</param>
    ''' <returns></returns>
    ''' <remarks>Note that if any module returns a result of breakChain, no further modules are processed</remarks>
    ''' <summary>
    ''' True while everything is reloaded and the other programs, like Kodi, do not have to get all of it again
    ''' </summary>
    Public Property SkipSync As Boolean

    ''' <summary>
    ''' True if a module gets the changes of movies or TV shows
    ''' </summary>
    Public ReadOnly Property AnySyncEnabled As Boolean
        Get
            Return externalGenericModules.Any(Function(f) f.ProcessorModule.Enabled AndAlso f.ProcessorModule.ModuleType.Any(Function(t) IsSync(t)))
        End Get
    End Property

    Private Shared Function IsSync(ByVal type As Enums.ModuleEventType) As Boolean
        Select Case type
            Case Enums.ModuleEventType.Sync_Movie, Enums.ModuleEventType.Sync_MovieSet, Enums.ModuleEventType.Sync_TVEpisode, Enums.ModuleEventType.Sync_TVSeason, Enums.ModuleEventType.Sync_TVShow
                Return True
        End Select
        Return False
    End Function

    Public Function RunGeneric(ByVal mType As Enums.ModuleEventType, ByRef _params As List(Of Object), Optional ByVal _singleobjekt As Object = Nothing, Optional ByVal RunOnlyOne As Boolean = False, Optional ByRef DBElement As Database.DBElement = Nothing) As Boolean
        If SkipSync AndAlso IsSync(mType) Then Return False
        logger.Trace(String.Format("[ModulesManager] [RunGeneric] [Start] <{0}>", mType.ToString))
        Dim ret As Interfaces.ModuleResult

        While Not ModulesLoaded
            Application.DoEvents()
        End While

        Try
            Dim modules As IEnumerable(Of _externalGenericModuleClass) = externalGenericModules.Where(Function(e) e.ProcessorModule.ModuleType.Contains(mType) AndAlso e.ProcessorModule.Enabled)
            If (modules.Count() <= 0) Then
                logger.Trace("[ModulesManager] [RunGeneric] No generic modules defined <{0}>", mType.ToString)
            Else
                For Each _externalGenericModule As _externalGenericModuleClass In modules
                    Try
                        logger.Trace("[ModulesManager] [RunGeneric] Run generic module <{0}>", _externalGenericModule.ProcessorModule.ModuleName)
                        ret = _externalGenericModule.ProcessorModule.RunGeneric(mType, _params, _singleobjekt, DBElement)
                    Catch ex As Exception
                        logger.Error("[ModulesManager] [RunGeneric] Run generic module <{0}>", _externalGenericModule.ProcessorModule.ModuleName)
                        logger.Error(ex, New StackFrame().GetMethod().Name)
                    End Try
                    If ret.breakChain OrElse RunOnlyOne Then Exit For
                Next
            End If
        Catch ex As Exception
            logger.Error(ex, New StackFrame().GetMethod().Name)
        End Try

        Return ret.Cancelled
    End Function

    Public Sub SaveSettings()
        While Not ModulesLoaded
            Application.DoEvents()
        End While

        ' Preserve old provider preferences for rollback, although retired add-ons never register.
        Dim tmpForXML = Master.eSettings.EmberModules.Where(Function(item) RetiredAssemblies.Contains(item.AssemblyName)).ToList()

        For Each _externalProcessorModule As _externalGenericModuleClass In externalGenericModules
            Dim t As New _XMLEmberModuleClass
            t.AssemblyName = _externalProcessorModule.AssemblyName
            t.AssemblyFileName = _externalProcessorModule.AssemblyFileName
            t.GenericEnabled = _externalProcessorModule.ProcessorModule.Enabled
            t.ContentType = _externalProcessorModule.ContentType
            tmpForXML.Add(t)
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Data_Movie In externalScrapersModules_Data_Movie
            Dim t As New _XMLEmberModuleClass
            t.AssemblyName = _externalScraperModule.AssemblyName
            t.AssemblyFileName = _externalScraperModule.AssemblyFileName
            t.ModuleEnabled = _externalScraperModule.ProcessorModule.ScraperEnabled
            t.ModuleOrder = _externalScraperModule.ModuleOrder
            t.ContentType = _externalScraperModule.ContentType
            tmpForXML.Add(t)
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Data_MovieSet In externalScrapersModules_Data_MovieSet
            Dim t As New _XMLEmberModuleClass
            t.AssemblyName = _externalScraperModule.AssemblyName
            t.AssemblyFileName = _externalScraperModule.AssemblyFileName
            t.ModuleEnabled = _externalScraperModule.ProcessorModule.ScraperEnabled
            t.ModuleOrder = _externalScraperModule.ModuleOrder
            t.ContentType = _externalScraperModule.ContentType
            tmpForXML.Add(t)
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Data_TV In externalScrapersModules_Data_TV
            Dim t As New _XMLEmberModuleClass
            t.AssemblyName = _externalScraperModule.AssemblyName
            t.AssemblyFileName = _externalScraperModule.AssemblyFileName
            t.ModuleEnabled = _externalScraperModule.ProcessorModule.ScraperEnabled
            t.ModuleOrder = _externalScraperModule.ModuleOrder
            t.ContentType = _externalScraperModule.ContentType
            tmpForXML.Add(t)
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Image_Movie In externalScrapersModules_Image_Movie
            Dim t As New _XMLEmberModuleClass
            t.AssemblyName = _externalScraperModule.AssemblyName
            t.AssemblyFileName = _externalScraperModule.AssemblyFileName
            t.ModuleEnabled = _externalScraperModule.ProcessorModule.ScraperEnabled
            t.ModuleOrder = _externalScraperModule.ModuleOrder
            t.ContentType = _externalScraperModule.ContentType
            tmpForXML.Add(t)
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Image_MovieSet In externalScrapersModules_Image_MovieSet
            Dim t As New _XMLEmberModuleClass
            t.AssemblyName = _externalScraperModule.AssemblyName
            t.AssemblyFileName = _externalScraperModule.AssemblyFileName
            t.ModuleEnabled = _externalScraperModule.ProcessorModule.ScraperEnabled
            t.ModuleOrder = _externalScraperModule.ModuleOrder
            t.ContentType = _externalScraperModule.ContentType
            tmpForXML.Add(t)
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Image_TV In externalScrapersModules_Image_TV
            Dim t As New _XMLEmberModuleClass
            t.AssemblyName = _externalScraperModule.AssemblyName
            t.AssemblyFileName = _externalScraperModule.AssemblyFileName
            t.ModuleEnabled = _externalScraperModule.ProcessorModule.ScraperEnabled
            t.ModuleOrder = _externalScraperModule.ModuleOrder
            t.ContentType = _externalScraperModule.ContentType
            tmpForXML.Add(t)
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Theme_Movie In externalScrapersModules_Theme_Movie
            Dim t As New _XMLEmberModuleClass
            t.AssemblyName = _externalScraperModule.AssemblyName
            t.AssemblyFileName = _externalScraperModule.AssemblyFileName
            t.ModuleEnabled = _externalScraperModule.ProcessorModule.ScraperEnabled
            t.ModuleOrder = _externalScraperModule.ModuleOrder
            t.ContentType = _externalScraperModule.ContentType
            tmpForXML.Add(t)
        Next
        For Each _externalTVScraperModule As _externalScraperModuleClass_Theme_TV In externalScrapersModules_Theme_TV
            Dim t As New _XMLEmberModuleClass
            t.AssemblyName = _externalTVScraperModule.AssemblyName
            t.AssemblyFileName = _externalTVScraperModule.AssemblyFileName
            t.ModuleEnabled = _externalTVScraperModule.ProcessorModule.ScraperEnabled
            t.ModuleOrder = _externalTVScraperModule.ModuleOrder
            t.ContentType = _externalTVScraperModule.ContentType
            tmpForXML.Add(t)
        Next
        For Each _externalScraperModule As _externalScraperModuleClass_Trailer_Movie In externalScrapersModules_Trailer_Movie
            Dim t As New _XMLEmberModuleClass
            t.AssemblyName = _externalScraperModule.AssemblyName
            t.AssemblyFileName = _externalScraperModule.AssemblyFileName
            t.ModuleEnabled = _externalScraperModule.ProcessorModule.ScraperEnabled
            t.ModuleOrder = _externalScraperModule.ModuleOrder
            t.ContentType = _externalScraperModule.ContentType
            tmpForXML.Add(t)
        Next
        'a module that could not be loaded this time keeps its settings
        tmpForXML.AddRange(Master.eSettings.EmberModules.Where(Function(item) FailedModules.Contains(item.AssemblyName, StringComparer.OrdinalIgnoreCase) AndAlso
                                                                   Not tmpForXML.Any(Function(f) f.AssemblyName = item.AssemblyName AndAlso f.ContentType = item.ContentType)).ToList())
        Master.eSettings.EmberModules = tmpForXML
        Master.eSettings.Save()
    End Sub

    ''' <summary>
    ''' Request that enabled movie scrapers perform their functions on the supplied movie
    ''' </summary>
    ''' <param name="DBElement">Movie to be scraped</param>
    ''' <param name="ScrapeType">What kind of scrape is being requested, such as whether user-validation is desired</param>
    ''' <param name="ScrapeOptions">What kind of data is being requested from the scrape</param>
    ''' <returns><c>True</c> if one of the scrapers was cancelled</returns>
    ''' <remarks>Note that if no movie scrapers are enabled, a silent warning is generated.</remarks>
    Public Function ScrapeData_Movie(ByRef DBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByVal ScrapeType As Enums.ScrapeType, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean) As Boolean
        Return ScrapeData_MovieWithOutcome(DBElement, ScrapeModifiers, ScrapeType, ScrapeOptions, showMessage) <> MetadataScrapeOutcome.Success
    End Function

    Public Function ScrapeData_MovieWithOutcome(ByRef DBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByVal ScrapeType As Enums.ScrapeType, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean, Optional requireMetadataProvider As Boolean = False) As MetadataScrapeOutcome
        Return ScrapeData_MovieWithOutcome(DBElement, ScrapeModifiers, ScrapeType, ScrapeOptions, showMessage, requireMetadataProvider, Nothing)
    End Function

    Public Function ScrapeData_MovieWithOutcome(ByRef DBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByVal ScrapeType As Enums.ScrapeType, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean, requireMetadataProvider As Boolean, cancellationPending As Func(Of Boolean)) As MetadataScrapeOutcome
        logger.Trace(String.Format("[ModulesManager] [ScrapeData_Movie] [Start] {0}", DBElement.Filename))
        If DBElement.IsOnline OrElse FileUtils.Common.CheckOnlineStatus_Movie(DBElement, showMessage) Then
            Dim ret As Interfaces.ModuleResult_Data_Movie
            Dim ScrapedList As New List(Of MediaContainers.Movie)
            Dim useMergePreview = Master.eSettings.MovieScraperMergePreview
            Dim applyVerifiedMerge = Master.eSettings.MovieScraperApplyVerifiedMerge AndAlso Not ScrapeModifiers.DoSearch
            Dim previewSources As List(Of (Name As String, Priority As Integer, Movie As MediaContainers.Movie)) = Nothing
            If useMergePreview OrElse applyVerifiedMerge Then
                previewSources = New List(Of (Name As String, Priority As Integer, Movie As MediaContainers.Movie))
            End If
            Dim retrievalFailed As Boolean = False

            While Not ModulesLoaded
                Application.DoEvents()
            End While

            Dim modules = externalScrapersModules_Data_Movie.Where(Function(e) e.ProcessorModule.ScraperEnabled).
                OrderBy(Function(e) e.ModuleOrder).Select(Function(e) e.ProcessorModule).ToArray()
            Dim useParallel = Master.eSettings.MovieScraperParallel AndAlso cancellationPending IsNot Nothing
            If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled

            'clean DBMovie if the movie is to be changed. For this, all existing (incorrect) information must be deleted and the images triggers set to remove.
            If (ScrapeType = Enums.ScrapeType.SingleScrape OrElse ScrapeType = Enums.ScrapeType.SingleAuto) AndAlso ScrapeModifiers.DoSearch Then
                DBElement.ImagesContainer = New MediaContainers.ImagesContainer
                'the date added and the watched state belong to the file, not to the wrong movie
                DBElement.Movie = New MediaContainers.Movie With {
                    .DateAdded = DBElement.Movie.DateAdded,
                    .Edition = DBElement.Edition,
                    .LastPlayed = DBElement.Movie.LastPlayed,
                    .PlayCount = DBElement.Movie.PlayCount,
                    .Title = StringUtils.FilterTitleFromPath_Movie(DBElement.Filename, DBElement.IsSingle, DBElement.Source.UseFolderName),
                    .VideoSource = DBElement.VideoSource,
                    .Year = StringUtils.FilterYearFromPath_Movie(DBElement.Filename, DBElement.IsSingle, DBElement.Source.UseFolderName)
                }
            End If

            'create a clone of DBMovie
            Dim oDBMovie As Database.DBElement = CType(DBElement.CloneDeep, Database.DBElement)

            If modules.Length = 0 Then
                logger.Warn("[ModulesManager] [ScrapeData_Movie] [Abort] No scrapers enabled")
            Else
                Dim pending As New Queue(Of Interfaces.ModuleResult_Data_Movie)
                For index As Integer = 0 To modules.Length - 1
                    If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled
                    Dim provider = modules(index)
                    logger.Trace(String.Format("[ModulesManager] [ScrapeData_Movie] [Using] {0}", provider.ModuleName))

                    If pending.Count = 0 AndAlso useParallel AndAlso ScrapeModifiers.MainNFO AndAlso Not ScrapeModifiers.DoSearch Then
                        pending = FetchMovieMetadataBatch(modules, index, oDBMovie.Movie.UniqueIDs, oDBMovie.Language, ScrapeOptions, cancellationPending)
                        If cancellationPending() Then Return MetadataScrapeOutcome.Cancelled
                    End If

                    If pending.Count > 0 Then
                        ret = pending.Dequeue()
                    Else
                        AddHandler provider.ScraperEvent, AddressOf Handler_ScraperEvent_Movie
                        Try
                            Dim cancellable = TryCast(provider, Interfaces.CancellableMovieMetadataProvider)
                            If cancellationPending IsNot Nothing AndAlso cancellable IsNot Nothing Then
                                ret = cancellable.ScrapeMovie(oDBMovie, ScrapeModifiers, ScrapeType, ScrapeOptions, cancellationPending)
                            Else
                                ret = provider.Scraper_Movie(oDBMovie, ScrapeModifiers, ScrapeType, ScrapeOptions)
                            End If
                        Catch ex As Exception
                            If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled
                            ret = MovieProviderFailed(provider.ModuleName, ex)
                        Finally
                            RemoveHandler provider.ScraperEvent, AddressOf Handler_ScraperEvent_Movie
                        End Try
                    End If

                    If ret.Cancelled OrElse If(cancellationPending?.Invoke(), False) Then
                        logger.Trace("[ModulesManager] [ScrapeData_Movie] Cancelled by provider")
                        Return MetadataScrapeOutcome.Cancelled
                    End If
                    retrievalFailed = retrievalFailed OrElse ret.RetrievalFailed

                    If ret.Result IsNot Nothing Then
                        ScrapedList.Add(ret.Result)
                        previewSources?.Add((provider.ModuleName, index + 1, ret.Result))

                        'set new informations for following scrapers
                        If ret.Result.UniqueIDsSpecified Then
                            oDBMovie.Movie.UniqueIDs.AddRange(ret.Result.UniqueIDs)
                        End If
                        If ret.Result.OriginalTitleSpecified Then
                            oDBMovie.Movie.OriginalTitle = ret.Result.OriginalTitle
                        End If
                        If ret.Result.TitleSpecified Then
                            oDBMovie.Movie.Title = ret.Result.Title
                        End If
                        If ret.Result.YearSpecified Then
                            oDBMovie.Movie.Year = ret.Result.Year
                        End If
                    End If
                    If ret.breakChain Then Exit For
                Next

                If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled

                'workaround to get trailer links from trailer scrapers
                If (Not requireMetadataProvider OrElse ScrapedList.Count > 0) AndAlso
                    ScrapeOptions.bMainTrailer AndAlso Master.eSettings.MovieScraperTrailerFromTrailerScrapers Then
                    Dim nTrailerList As New List(Of MediaContainers.MediaFile)
                    If Instance.ScrapeTrailer_Movie(oDBMovie, Enums.ModifierType.MainTrailer, nTrailerList, cancellationPending) Then
                        Return MetadataScrapeOutcome.Cancelled
                    End If
                    If nTrailerList IsNot Nothing Then
                        Dim newPreferredTrailer As New MediaContainers.MediaFile
                        If MediaFiles.GetPreferredMovieTrailer(nTrailerList, newPreferredTrailer) Then
                            If newPreferredTrailer IsNot Nothing AndAlso newPreferredTrailer.UrlForNfoSpecified Then
                                Dim trailerMovie As New MediaContainers.Movie With {
                                                .Scrapersource = newPreferredTrailer.Scraper,
                                                .Trailer = newPreferredTrailer.UrlForNfo
                                                }
                                ScrapedList.Add(trailerMovie)
                                previewSources?.Add((newPreferredTrailer.Scraper, modules.Length + 1, trailerMovie))
                            End If
                        End If
                    End If
                End If

                If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled

                'Merge scraperresults considering global datascraper settings
                Dim preview = MovieMergePreview.TryCapture(DBElement.Movie, DBElement.Language, ScrapeOptions, previewSources)
                If DBElement.Source.UseOriginalTitle Then preview?.KeepOriginalTitle()
                DBElement = NFO.MergeDataScraperResults_Movie(DBElement, ScrapedList, ScrapeType, ScrapeOptions)
                If useMergePreview Then preview?.LogComparison(DBElement.Movie)
                If applyVerifiedMerge AndAlso Not retrievalFailed AndAlso Not If(cancellationPending?.Invoke(), False) Then
                    preview?.ApplyVerifiedText(DBElement.Movie)
                End If

                'create cache paths for Actor Thumbs
                DBElement.Movie.CreateCachePaths_ActorsThumbs()
            End If

            Return CompleteMetadataScrape("ScrapeData_Movie", ScrapedList.Count, retrievalFailed)
        Else
            logger.Trace(String.Format("[ModulesManager] [ScrapeData_Movie] [Abort] [Offline] {0}", DBElement.Filename))
            Return MetadataScrapeOutcome.Offline
        End If
    End Function

    Private Shared Function FetchMovieMetadataBatch(providers As Interfaces.ScraperModule_Data_Movie(), first As Integer,
                                                     ids As MediaContainers.UniqueidContainer, language As String,
                                                     options As Structures.ScrapeOptions, cancellationPending As Func(Of Boolean)) As Queue(Of Interfaces.ModuleResult_Data_Movie)
        Dim imdbId = ids.IMDbId
        Dim tmdbId = ids.TMDbId
        Dim hasIMDb = Not String.IsNullOrEmpty(imdbId) AndAlso System.Text.RegularExpressions.Regex.IsMatch(imdbId, "\Att[0-9]{7,}\z")
        Dim fetches As New List(Of (Name As String, Fetch As Func(Of Interfaces.ModuleResult_Data_Movie)))

        For index = first To providers.Length - 1
            If cancellationPending() Then Exit For
            Dim provider = providers(index)
            Dim byTMDb = TryCast(provider, Interfaces.MovieMetadataByTMDbId)
            Dim byIMDb = TryCast(provider, Interfaces.MovieMetadataByIMDbId)
            Dim byConfirmedIds = TryCast(provider, Interfaces.MovieMetadataByConfirmedIds)
            Dim fetch As Func(Of Interfaces.ModuleResult_Data_Movie) = Nothing
            Try
                If byTMDb IsNot Nothing AndAlso tmdbId > 0 Then
                    fetch = byTMDb.PrepareMovieFetch(tmdbId, language, options, cancellationPending)
                ElseIf byIMDb IsNot Nothing AndAlso hasIMDb Then
                    fetch = byIMDb.PrepareMovieFetch(imdbId, language, options, cancellationPending)
                ElseIf byConfirmedIds IsNot Nothing AndAlso (hasIMDb OrElse tmdbId > 0) Then
                    fetch = byConfirmedIds.PrepareMovieFetch(imdbId, tmdbId, options, cancellationPending)
                End If
            Catch ex As Exception
                logger.Warn("[ModulesManager] [ScrapeData_Movie] {0} parallel preparation failed: {1}", provider.ModuleName, ex.GetType().Name)
            End Try
            ' Unprepared providers may identify a title, update chain inputs, or show a dialog.
            If fetch Is Nothing Then Exit For
            fetches.Add((provider.ModuleName, fetch))
            ' Apply any corrected identity before preparing later fetches.
            If byTMDb IsNot Nothing Then Exit For
        Next

        Dim results As New Queue(Of Interfaces.ModuleResult_Data_Movie)
        If cancellationPending() OrElse fetches.Count = 0 Then Return results
        If fetches.Count = 1 Then
            results.Enqueue(FetchMovieProvider(fetches(0).Name, fetches(0).Fetch, cancellationPending))
            Return results
        End If

        logger.Trace("[ModulesManager] [ScrapeData_Movie] Fetching movie metadata concurrently: {0}",
                     String.Join(", ", fetches.Select(Function(job) job.Name)))
        Dim tasks = fetches.Select(Function(job) Task.Run(Function() FetchMovieProvider(job.Name, job.Fetch, cancellationPending))).ToArray()
        ' Drain before applying results in configured order.
        Return New Queue(Of Interfaces.ModuleResult_Data_Movie)(Task.WhenAll(tasks).GetAwaiter().GetResult())
    End Function

    Private Shared Function FetchMovieProvider(name As String, fetch As Func(Of Interfaces.ModuleResult_Data_Movie),
                                                cancellationPending As Func(Of Boolean)) As Interfaces.ModuleResult_Data_Movie
        Do
            If cancellationPending() Then Return New Interfaces.ModuleResult_Data_Movie With {.Cancelled = True}
        Loop Until MovieMetadataFetchSlots.Wait(50)
        Try
            If cancellationPending() Then Return New Interfaces.ModuleResult_Data_Movie With {.Cancelled = True}
            Return fetch()
        Catch ex As Exception
            Return MovieProviderFailed(name, ex)
        Finally
            MovieMetadataFetchSlots.Release()
        End Try
    End Function

    Private Shared Function MovieProviderFailed(name As String, exception As Exception) As Interfaces.ModuleResult_Data_Movie
        ' Exception messages can contain authenticated request URLs.
        logger.Warn("[ModulesManager] [ScrapeData_Movie] {0} failed: {1}", name, exception.GetBaseException().GetType().Name)
        Return New Interfaces.ModuleResult_Data_Movie With {.RetrievalFailed = True}
    End Function
    ''' <summary>
    ''' Request that enabled movie scrapers perform their functions on the supplied movie
    ''' </summary>
    ''' <param name="DBElement">MovieSet to be scraped. Scraper will directly manipulate this structure</param>
    ''' <param name="ScrapeType">What kind of scrape is being requested, such as whether user-validation is desired</param>
    ''' <param name="ScrapeOptions">What kind of data is being requested from the scrape</param>
    ''' <returns><c>True</c> if one of the scrapers was cancelled</returns>
    ''' <remarks>Note that if no movie set scrapers are enabled, a silent warning is generated.</remarks>
    Public Function ScrapeData_MovieSet(ByRef DBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByVal ScrapeType As Enums.ScrapeType, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean, Optional cancellationPending As Func(Of Boolean) = Nothing) As Boolean
        Return ScrapeData_MovieSetWithOutcome(DBElement, ScrapeModifiers, ScrapeType, ScrapeOptions, cancellationPending) <> MetadataScrapeOutcome.Success
    End Function

    Public Function ScrapeData_MovieSetWithOutcome(ByRef DBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByVal ScrapeType As Enums.ScrapeType, ByVal ScrapeOptions As Structures.ScrapeOptions,
                                                   cancellationPending As Func(Of Boolean)) As MetadataScrapeOutcome
        logger.Trace(String.Format("[ModulesManager] [ScrapeData_MovieSet] [Start] {0}", DBElement.MovieSet.Title))
        'If DBMovieSet.IsOnline OrElse FileUtils.Common.CheckOnlineStatus_MovieSet(DBMovieSet, showMessage) Then
        Dim modules As IEnumerable(Of _externalScraperModuleClass_Data_MovieSet) = externalScrapersModules_Data_MovieSet.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
        Dim ret As Interfaces.ModuleResult_Data_MovieSet
        Dim ScrapedList As New List(Of MediaContainers.Movieset)

        While Not ModulesLoaded
            Application.DoEvents()
        End While

        'clean DBMovie if the movie is to be changed. For this, all existing (incorrect) information must be deleted and the images triggers set to remove.
        If (ScrapeType = Enums.ScrapeType.SingleScrape OrElse ScrapeType = Enums.ScrapeType.SingleAuto) AndAlso ScrapeModifiers.DoSearch Then
            Dim tmpTitle As String = DBElement.MovieSet.Title

            DBElement.ImagesContainer = New MediaContainers.ImagesContainer
            DBElement.MovieSet = New MediaContainers.Movieset With {
                .Title = tmpTitle
            }
        End If

        'create a clone of DBMovieSet
        Dim oDBMovieSet As Database.DBElement = CType(DBElement.CloneDeep, Database.DBElement)

        If (modules.Count() <= 0) Then
            logger.Warn("[ModulesManager] [ScrapeData_MovieSet] [Abort] No scrapers enabled")
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Data_MovieSet In modules
                If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled
                logger.Trace(String.Format("[ModulesManager] [ScrapeData_MovieSet] [Using] {0}", _externalScraperModule.ProcessorModule.ModuleName))
                AddHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_MovieSet

                Dim cancellable = TryCast(_externalScraperModule.ProcessorModule, Interfaces.CancellableMovieSetMetadataProvider)
                Try
                    ret = If(cancellable IsNot Nothing AndAlso cancellationPending IsNot Nothing,
                             cancellable.ScrapeMovieSet(oDBMovieSet, ScrapeModifiers, ScrapeType, ScrapeOptions, cancellationPending),
                             _externalScraperModule.ProcessorModule.Scraper(oDBMovieSet, ScrapeModifiers, ScrapeType, ScrapeOptions))
                Finally
                    RemoveHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_MovieSet
                End Try

                If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled
                If ret.Cancelled Then
                    logger.Trace(String.Format("[ModulesManager] [ScrapeData_MovieSet] [Cancelled] [No Scraper Results] {0}", DBElement.MovieSet.Title))
                    Return MetadataScrapeOutcome.Cancelled
                End If

                If ret.Result IsNot Nothing Then
                    ScrapedList.Add(ret.Result)

                    'set new informations for following scrapers
                    If ret.Result.UniqueIDsSpecified Then
                        oDBMovieSet.MovieSet.UniqueIDs.AddRange(ret.Result.UniqueIDs)
                    End If
                    If ret.Result.TitleSpecified Then
                        oDBMovieSet.MovieSet.Title = ret.Result.Title
                    End If
                End If
                If ret.breakChain Then Exit For
            Next

            'Merge scraperresults considering global datascraper settings
            DBElement = NFO.MergeDataScraperResults_MovieSet(DBElement, ScrapedList, ScrapeType, ScrapeOptions)
        End If

        If ScrapedList.Count > 0 Then
            logger.Trace(String.Format("[ModulesManager] [ScrapeData_MovieSet] [Done] {0}", DBElement.MovieSet.Title))
        Else
            logger.Trace(String.Format("[ModulesManager] [ScrapeData_MovieSet] [Done] [No Scraper Results] {0}", DBElement.MovieSet.Title))
            Return MetadataScrapeOutcome.NoResult
        End If
        Return MetadataScrapeOutcome.Success
        'Else
        'Return True 'Cancelled
        'End If
    End Function

    Public Function ScrapeData_TVEpisode(ByRef DBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean) As Boolean
        Return ScrapeData_TVEpisodeWithOutcome(DBElement, ScrapeOptions, showMessage) <> MetadataScrapeOutcome.Success
    End Function

    Public Function ScrapeData_TVEpisodeWithOutcome(ByRef DBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean) As MetadataScrapeOutcome
        Return ScrapeData_TVEpisodeWithOutcome(DBElement, ScrapeOptions, showMessage, Nothing)
    End Function

    Public Function ScrapeData_TVEpisodeWithOutcome(ByRef DBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean,
                                                   cancellationPending As Func(Of Boolean)) As MetadataScrapeOutcome
        Return ScrapeData_TVEpisodeWithOutcome(DBElement, ScrapeOptions, showMessage, cancellationPending, False)
    End Function

    Public Function ScrapeData_TVEpisodeWithOutcome(ByRef DBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean,
                                                   cancellationPending As Func(Of Boolean), previewOnly As Boolean) As MetadataScrapeOutcome
        If If(cancellationPending?.Invoke(), False) Then
            If Not previewOnly Then TVSeasonMergePreview.LogEvaluation("Episode", "skipped-cancelled", 0)
            Return MetadataScrapeOutcome.Cancelled
        End If
        If previewOnly AndAlso Not TVEpisodeMergePreview.HasLibraryIdentity(DBElement) Then
            logger.Trace("[TV Episode Merge Preview] skipped=unconfirmed-library-identity")
            Return MetadataScrapeOutcome.UnconfirmedIdentity
        End If
        logger.Trace(String.Format("[ModulesManager] [ScrapeData_TVEpisode] [Start] {0}", DBElement.Filename))
        If DBElement.IsOnline OrElse FileUtils.Common.CheckOnlineStatus_TVShow(DBElement, showMessage) Then
            Dim modules = externalScrapersModules_Data_TV.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder).ToArray()
            Dim ret As Interfaces.ModuleResult_Data_TVEpisode
            Dim ScrapedList As New List(Of MediaContainers.EpisodeDetails)
            Dim skipEvaluation = If(previewOnly, String.Empty, TVSeasonMergePreview.ApplicationSkip(
                ScrapeOptions.bEpisodeTitle OrElse ScrapeOptions.bEpisodePlot, TVEpisodeMergePreview.HasLibraryIdentity(DBElement)))
            Dim applyText = Not previewOnly AndAlso skipEvaluation.Length = 0
            Dim previewSources = If(previewOnly OrElse applyText, New List(Of (Name As String, Priority As Integer, Episode As MediaContainers.EpisodeDetails)), Nothing)
            Dim retrievalFailed As Boolean = False
            Dim failureAffectsEvaluation As Boolean = False
            Dim unavailableProviders As Integer

            While Not ModulesLoaded
                Application.DoEvents()
            End While

            'create a clone of DBTV
            Dim oEpisode As Database.DBElement = CType(DBElement.CloneDeep, Database.DBElement)

            If (modules.Count() <= 0) Then
                logger.Warn("[ModulesManager] [ScrapeData_TVEpisode] [Abort] No scrapers enabled")
                If Not previewOnly Then TVSeasonMergePreview.LogEvaluation("Episode", "skipped-no-providers", 0)
            Else
                Dim pending As New Queue(Of Interfaces.ModuleResult_Data_TVEpisode)
                For index = 0 To modules.Length - 1
                    Dim _externalScraperModule = modules(index)
                    If pending.Count = 0 AndAlso Master.eSettings.TVScraperParallel AndAlso cancellationPending IsNot Nothing AndAlso
                        index + 1 < modules.Length AndAlso TVEpisodeMergePreview.HasLibraryIdentity(DBElement) AndAlso
                        NFO.TVChildIdEvidence(DBElement.TVShow.UniqueIDs, oEpisode.TVShow.UniqueIDs) = "id-match" AndAlso
                        NFO.TVChildIdEvidence(DBElement.TVEpisode.UniqueIDs, oEpisode.TVEpisode.UniqueIDs) = "id-match" Then
                        Dim first = TryCast(_externalScraperModule.ProcessorModule, Interfaces.TVEpisodeMetadataByConfirmedId)
                        Dim second = TryCast(modules(index + 1).ProcessorModule, Interfaces.TVEpisodeMetadataByConfirmedId)
                        If first IsNot Nothing AndAlso second IsNot Nothing AndAlso first IsNot second Then
                            pending = FetchTVChildBatch("TVEpisode", _externalScraperModule.ProcessorModule.ModuleName,
                                modules(index + 1).ProcessorModule.ModuleName,
                                Function() first.PrepareConfirmedEpisodeFetch(oEpisode, ScrapeOptions, cancellationPending),
                                Function() second.PrepareConfirmedEpisodeFetch(oEpisode, ScrapeOptions, cancellationPending),
                                Function() New Interfaces.ModuleResult_Data_TVEpisode With {.Cancelled = True},
                                Function() New Interfaces.ModuleResult_Data_TVEpisode With {.RetrievalFailed = True},
                                cancellationPending)
                        End If
                    End If
                    If If(cancellationPending?.Invoke(), False) Then
                        Return MetadataScrapeOutcome.Cancelled
                    End If
                    logger.Trace(String.Format("[ModulesManager] [ScrapeData_TVEpisode] [Using] {0}", _externalScraperModule.ProcessorModule.ModuleName))
                    If pending.Count > 0 Then
                        ret = pending.Dequeue()
                    Else
                        AddHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_TV

                        Try
                            Dim provider = _externalScraperModule.ProcessorModule
                            Dim cancellable = TryCast(provider, Interfaces.CancellableTVMetadataProvider)
                            ret = If(cancellable IsNot Nothing AndAlso cancellationPending IsNot Nothing,
                                     cancellable.ScrapeTVEpisode(oEpisode, ScrapeOptions, cancellationPending),
                                     provider.Scraper_TVEpisode(oEpisode, ScrapeOptions))
                        Finally
                            RemoveHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_TV
                        End Try
                    End If

                    If ret.Cancelled OrElse If(cancellationPending?.Invoke(), False) Then
                        logger.Trace("[ModulesManager] [ScrapeData_TVEpisode] Cancelled by provider")
                        If Not previewOnly Then TVSeasonMergePreview.LogEvaluation("Episode", "skipped-cancelled", ScrapedList.Count)
                        Return MetadataScrapeOutcome.Cancelled
                    End If
                    retrievalFailed = retrievalFailed OrElse ret.RetrievalFailed
                    If ret.RetrievalFailed Then
                        If ret.Result IsNot Nothing OrElse ret.breakChain Then
                            failureAffectsEvaluation = True
                        Else
                            unavailableProviders += 1
                        End If
                    End If

                    If ret.Result IsNot Nothing Then
                        previewSources?.Add((_externalScraperModule.ProcessorModule.ModuleName, _externalScraperModule.ModuleOrder, ret.Result))
                        If NFO.TVChildIdEvidence(DBElement.TVEpisode.UniqueIDs, ret.Result.UniqueIDs) = "id-conflict" Then
                            logger.Trace("[TV Child Identity] episode provider={0} result=id-conflict", _externalScraperModule.ProcessorModule.ModuleName)
                            If ret.breakChain Then Exit For
                            Continue For
                        End If
                        ScrapedList.Add(ret.Result)

                        'set new informations for following scrapers
                        If ret.Result.UniqueIDsSpecified Then
                            oEpisode.TVEpisode.UniqueIDs.AddRange(ret.Result.UniqueIDs)
                        End If
                        If Not oEpisode.TVEpisode.AiredSpecified AndAlso ret.Result.AiredSpecified Then
                            oEpisode.TVEpisode.Aired = ret.Result.Aired
                        End If
                        'Only the aired order accepts newly identified aired coordinates.
                        If oEpisode.Ordering = Enums.EpisodeOrdering.Standard Then
                            If oEpisode.TVEpisode.Episode < 0 AndAlso ret.Result.EpisodeSpecified Then oEpisode.TVEpisode.Episode = ret.Result.Episode
                            If oEpisode.TVEpisode.Season < 0 AndAlso ret.Result.SeasonSpecified Then oEpisode.TVEpisode.Season = ret.Result.Season
                        End If
                        If ret.Result.TitleSpecified Then
                            oEpisode.TVEpisode.Title = ret.Result.Title
                        End If
                    End If
                    If ret.breakChain Then Exit For
                Next

                'Merge scraperresults considering global datascraper settings
                If If(cancellationPending?.Invoke(), False) Then
                    If Not previewOnly Then TVSeasonMergePreview.LogEvaluation("Episode", "skipped-cancelled", ScrapedList.Count)
                    Return MetadataScrapeOutcome.Cancelled
                End If
                If previewOnly AndAlso previewSources.Count > 0 Then
                    Dim merged = CType(DBElement.CloneDeep, Database.DBElement)
                    Dim mergedLegacy = NFO.MergeTVEpisodeSingle(merged, ScrapedList, ScrapeOptions)
                    Dim compared = TVEpisodeMergePreview.LogComparison(DBElement, merged.TVEpisode, ScrapeOptions, previewSources)
                    If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled
                    Return If(mergedLegacy AndAlso compared, MetadataScrapeOutcome.Success, MetadataScrapeOutcome.UnconfirmedIdentity)
                ElseIf previewOnly Then
                    logger.Trace("[TV Episode Merge Preview] skipped=no-provider-results")
                    Return CompleteMetadataScrape("ScrapeData_TVEpisode", 0, retrievalFailed)
                End If
                Dim candidateCount = If(previewSources?.Count, ScrapedList.Count)
                If applyText Then
                    If failureAffectsEvaluation Then
                        skipEvaluation = "skipped-provider-failure"
                    ElseIf candidateCount < 2 Then
                        skipEvaluation = "skipped-insufficient-candidates"
                    End If
                End If
                Dim before = If(skipEvaluation.Length = 0, CType(DBElement.CloneDeep, Database.DBElement), Nothing)
                If ScrapedList.Count > 0 AndAlso Not NFO.MergeTVEpisodeSingle(DBElement, ScrapedList, ScrapeOptions) Then
                    TVSeasonMergePreview.LogEvaluation("Episode", "skipped-legacy-identity", candidateCount)
                    Return CompleteMetadataScrape("ScrapeData_TVEpisode", 0, retrievalFailed)
                End If
                If before IsNot Nothing AndAlso Not If(cancellationPending?.Invoke(), False) Then
                    TVEpisodeMergePreview.ApplyVerifiedText(before, DBElement.TVEpisode, ScrapeOptions, previewSources, unavailableProviders)
                Else
                    TVSeasonMergePreview.LogEvaluation("Episode", If(before Is Nothing, skipEvaluation, "skipped-cancelled"), candidateCount,
                        unavailableProviders:=unavailableProviders)
                End If

                'create cache paths for Actor Thumbs
                DBElement.TVEpisode.CreateCachePaths_ActorsThumbs()
            End If

            Return CompleteMetadataScrape("ScrapeData_TVEpisode", ScrapedList.Count, retrievalFailed)
        Else
            If Not previewOnly Then TVSeasonMergePreview.LogEvaluation("Episode", "skipped-offline", 0)
            logger.Trace(String.Format("[ModulesManager] [ScrapeData_TVEpisode] [Abort] [Offline] {0}", DBElement.Filename))
            Return MetadataScrapeOutcome.Offline
        End If
    End Function

    Public Function ScrapeData_TVSeason(ByRef DBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean) As Boolean
        Return ScrapeData_TVSeason(DBElement, ScrapeOptions, showMessage, Nothing)
    End Function

    Public Function ScrapeData_TVSeason(ByRef DBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean,
                                       cancellationPending As Func(Of Boolean)) As Boolean
        Return ScrapeData_TVSeason(DBElement, ScrapeOptions, showMessage, cancellationPending, False)
    End Function

    Public Function ScrapeData_TVSeason(ByRef DBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean,
                                       cancellationPending As Func(Of Boolean), allowParentSelection As Boolean) As Boolean
        Return ScrapeData_TVSeason(DBElement, ScrapeOptions, showMessage, cancellationPending, allowParentSelection, False)
    End Function

    Public Function ScrapeData_TVSeason(ByRef DBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean,
                                       cancellationPending As Func(Of Boolean), allowParentSelection As Boolean, previewOnly As Boolean) As Boolean
        Return ScrapeData_TVSeasonWithOutcome(DBElement, ScrapeOptions, showMessage, cancellationPending, allowParentSelection, previewOnly) <>
            MetadataScrapeOutcome.Success
    End Function

    Public Function ScrapeData_TVSeasonWithOutcome(ByRef DBElement As Database.DBElement, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean,
                                                   cancellationPending As Func(Of Boolean), allowParentSelection As Boolean, previewOnly As Boolean) As MetadataScrapeOutcome
        If If(cancellationPending?.Invoke(), False) Then
            If Not previewOnly Then TVSeasonMergePreview.LogEvaluation("Season", "skipped-cancelled", 0)
            Return MetadataScrapeOutcome.Cancelled
        End If
        If previewOnly AndAlso Not TVSeasonMergePreview.HasLibraryIdentity(DBElement) Then
            logger.Trace("[TV Season Merge Preview] skipped=unconfirmed-library-identity")
            Return MetadataScrapeOutcome.UnconfirmedIdentity
        End If
        logger.Trace(String.Format("[ModulesManager] [ScrapeData_TVSeason] [Start] {0}: Season {1}", DBElement.TVShow.Title, DBElement.TVSeason.Season))
        If DBElement.IsOnline OrElse FileUtils.Common.CheckOnlineStatus_TVShow(DBElement, showMessage) Then
            Dim modules = externalScrapersModules_Data_TV.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder).ToArray()
            Dim ret As Interfaces.ModuleResult_Data_TVSeason
            Dim ScrapedList As New List(Of MediaContainers.SeasonDetails)
            Dim skipEvaluation = If(previewOnly, String.Empty, TVSeasonMergePreview.ApplicationSkip(
                ScrapeOptions.bSeasonTitle OrElse ScrapeOptions.bSeasonPlot, TVSeasonMergePreview.HasLibraryIdentity(DBElement)))
            Dim applyText = Not previewOnly AndAlso skipEvaluation.Length = 0
            Dim previewSources = If(previewOnly OrElse applyText, New List(Of (Name As String, Priority As Integer, Season As MediaContainers.SeasonDetails)), Nothing)

            While Not ModulesLoaded
                Application.DoEvents()
            End While

            'create a clone of DBTV
            Dim oSeason As Database.DBElement = CType(DBElement.CloneDeep, Database.DBElement)
            Dim resolvedParentId As Integer

            If (modules.Count() <= 0) Then
                logger.Warn("[ModulesManager] [ScrapeData_TVSeason] [Abort] No scrapers enabled")
                If Not previewOnly Then TVSeasonMergePreview.LogEvaluation("Season", "skipped-no-providers", 0)
            Else
                Dim pending As New Queue(Of Interfaces.ModuleResult_Data_TVSeason)
                For index = 0 To modules.Length - 1
                    Dim _externalScraperModule = modules(index)
                    If pending.Count = 0 AndAlso Master.eSettings.TVScraperParallel AndAlso cancellationPending IsNot Nothing AndAlso
                        index + 1 < modules.Length AndAlso TVSeasonMergePreview.HasLibraryIdentity(DBElement) AndAlso
                        NFO.TVChildIdEvidence(DBElement.TVShow.UniqueIDs, oSeason.TVShow.UniqueIDs) = "id-match" AndAlso
                        NFO.TVChildIdEvidence(DBElement.TVSeason.UniqueIDs, oSeason.TVSeason.UniqueIDs) = "id-match" Then
                        Dim first = TryCast(_externalScraperModule.ProcessorModule, Interfaces.TVSeasonMetadataByConfirmedId)
                        Dim second = TryCast(modules(index + 1).ProcessorModule, Interfaces.TVSeasonMetadataByConfirmedId)
                        If first IsNot Nothing AndAlso second IsNot Nothing AndAlso first IsNot second Then
                            pending = FetchTVChildBatch("TVSeason", _externalScraperModule.ProcessorModule.ModuleName,
                                modules(index + 1).ProcessorModule.ModuleName,
                                Function() first.PrepareConfirmedSeasonFetch(oSeason, ScrapeOptions, cancellationPending),
                                Function() second.PrepareConfirmedSeasonFetch(oSeason, ScrapeOptions, cancellationPending),
                                Function() New Interfaces.ModuleResult_Data_TVSeason With {.Cancelled = True},
                                Function() New Interfaces.ModuleResult_Data_TVSeason(),
                                cancellationPending)
                        End If
                    End If
                    If If(cancellationPending?.Invoke(), False) Then
                        Return MetadataScrapeOutcome.Cancelled
                    End If
                    logger.Trace(String.Format("[ModulesManager] [ScrapeData_TVSeason] [Using] {0}", _externalScraperModule.ProcessorModule.ModuleName))
                    If pending.Count > 0 Then
                        ret = pending.Dequeue()
                    Else
                        AddHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_TV

                        Try
                            Dim provider = _externalScraperModule.ProcessorModule
                            Dim cancellable = TryCast(provider, Interfaces.CancellableTVMetadataProvider)
                            Dim interactive = TryCast(provider, Interfaces.InteractiveTVSeasonMetadataProvider)
                            If allowParentSelection AndAlso Not previewOnly AndAlso interactive IsNot Nothing Then
                                ret = interactive.ScrapeTVSeasonWithIdentification(oSeason, ScrapeOptions, cancellationPending)
                            Else
                                ret = If(cancellable IsNot Nothing AndAlso cancellationPending IsNot Nothing,
                                         cancellable.ScrapeTVSeason(oSeason, ScrapeOptions, cancellationPending),
                                         provider.Scraper_TVSeason(oSeason, ScrapeOptions))
                            End If
                        Finally
                            RemoveHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_TV
                        End Try
                    End If

                    If ret.Cancelled OrElse If(cancellationPending?.Invoke(), False) Then
                        If Not previewOnly Then TVSeasonMergePreview.LogEvaluation("Season", "skipped-cancelled", ScrapedList.Count)
                        Return MetadataScrapeOutcome.Cancelled
                    End If

                    If ret.Result IsNot Nothing Then
                        logger.Trace("[TV Child Identity] season ordering={0} parent-known={1} parent-resolved={2} provider={3} ids={4} library-season={5} returned-season={6}",
                            DBElement.Ordering, DBElement.TVShow.UniqueIDsSpecified, ret.ResolvedParentTMDbId > 0,
                            _externalScraperModule.ProcessorModule.ModuleName, NFO.TVChildIdEvidence(DBElement.TVSeason.UniqueIDs, ret.Result.UniqueIDs),
                            DBElement.TVSeason.Season, ret.Result.Season)
                        ScrapedList.Add(ret.Result)
                        previewSources?.Add((_externalScraperModule.ProcessorModule.ModuleName, _externalScraperModule.ModuleOrder, ret.Result))
                        If ret.ResolvedParentTMDbId > 0 AndAlso oSeason.TVShow.UniqueIDs.TMDbId <= 0 Then
                            resolvedParentId = ret.ResolvedParentTMDbId
                            oSeason.TVShow.UniqueIDs.TMDbId = resolvedParentId
                        End If

                        'set new informations for following scrapers
                        If ret.Result.UniqueIDsSpecified Then
                            oSeason.TVSeason.UniqueIDs.AddRange(ret.Result.UniqueIDs)
                        End If
                    End If
                    If ret.breakChain Then Exit For
                Next

                'Merge scraperresults considering global datascraper settings
                If previewOnly Then
                    If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled
                    If ScrapedList.Count > 0 Then
                        Dim merged = CType(DBElement.CloneDeep, Database.DBElement)
                        NFO.MergeDataScraperResults_TVSeason(merged, ScrapedList, ScrapeOptions)
                        If Not TVSeasonMergePreview.LogComparison(DBElement, merged.TVSeason, ScrapeOptions, previewSources) Then
                            Return MetadataScrapeOutcome.UnconfirmedIdentity
                        End If
                    End If
                Else
                    Dim candidateCount = If(previewSources?.Count, ScrapedList.Count)
                    If applyText Then
                        If resolvedParentId > 0 Then
                            skipEvaluation = "skipped-parent-resolved-during-scrape"
                        ElseIf candidateCount < 2 Then
                            skipEvaluation = "skipped-insufficient-candidates"
                        End If
                    End If
                    Dim before = If(skipEvaluation.Length = 0, CType(DBElement.CloneDeep, Database.DBElement), Nothing)
                    DBElement = NFO.MergeDataScraperResults_TVSeason(DBElement, ScrapedList, ScrapeOptions)
                    If before IsNot Nothing AndAlso Not If(cancellationPending?.Invoke(), False) Then
                        TVSeasonMergePreview.ApplyVerifiedText(before, DBElement.TVSeason, ScrapeOptions, previewSources)
                    Else
                        TVSeasonMergePreview.LogEvaluation("Season", If(before Is Nothing, skipEvaluation, "skipped-cancelled"), candidateCount)
                    End If
                End If
                If Not previewOnly AndAlso resolvedParentId > 0 AndAlso DBElement.TVShow.UniqueIDs.TMDbId <= 0 Then
                    DBElement.TVShow.UniqueIDs.TMDbId = resolvedParentId
                    DBElement.ResolvedSeasonParentTMDbId = resolvedParentId
                End If
            End If

            If ScrapedList.Count > 0 Then
                logger.Trace(String.Format("[ModulesManager] [ScrapeData_TVSeason] [Done] {0}: Season {1}", DBElement.TVShow.Title, DBElement.TVSeason.Season))
            Else
                If previewOnly AndAlso previewSources.Count = 0 Then logger.Trace("[TV Season Merge Preview] skipped=no-provider-results")
                logger.Trace(String.Format("[ModulesManager] [ScrapeData_TVSeason] [Done] [No Scraper Results] {0}: Season {1}", DBElement.TVShow.Title, DBElement.TVSeason.Season))
                Return MetadataScrapeOutcome.NoResult
            End If
            Return MetadataScrapeOutcome.Success
        Else
            If Not previewOnly Then TVSeasonMergePreview.LogEvaluation("Season", "skipped-offline", 0)
            logger.Trace(String.Format("[ModulesManager] [ScrapeData_TVSeason] [Abort] [Offline] {0}: Season {1}", DBElement.TVShow.Title, DBElement.TVSeason.Season))
            Return MetadataScrapeOutcome.Offline
        End If
    End Function
    ''' <summary>
    ''' Request that enabled movie scrapers perform their functions on the supplied movie
    ''' </summary>
    ''' <param name="DBElement">Show to be scraped</param>
    ''' <param name="ScrapeType">What kind of scrape is being requested, such as whether user-validation is desired</param>
    ''' <param name="ScrapeOptions">What kind of data is being requested from the scrape</param>
    ''' <returns><c>True</c> if one of the scrapers was cancelled</returns>
    ''' <remarks>Note that if no movie scrapers are enabled, a silent warning is generated.</remarks>
    Public Function ScrapeData_TVShow(ByRef DBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByVal ScrapeType As Enums.ScrapeType, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean) As Boolean
        Return ScrapeData_TVShowWithOutcome(DBElement, ScrapeModifiers, ScrapeType, ScrapeOptions, showMessage) <> MetadataScrapeOutcome.Success
    End Function

    Public Function ScrapeData_TVShowWithOutcome(ByRef DBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByVal ScrapeType As Enums.ScrapeType, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean) As MetadataScrapeOutcome
        Return ScrapeData_TVShowWithOutcome(DBElement, ScrapeModifiers, ScrapeType, ScrapeOptions, showMessage, Nothing)
    End Function

    Public Function ScrapeData_TVShowWithOutcome(ByRef DBElement As Database.DBElement, ByRef ScrapeModifiers As Structures.ScrapeModifiers, ByVal ScrapeType As Enums.ScrapeType, ByVal ScrapeOptions As Structures.ScrapeOptions, ByVal showMessage As Boolean,
                                                cancellationPending As Func(Of Boolean)) As MetadataScrapeOutcome
        logger.Trace(String.Format("[ModulesManager] [ScrapeData_TVShow] [Start] {0}", DBElement.TVShow.Title))
        Dim elapsed = Diagnostics.Stopwatch.StartNew()
        ScrapeModifiers.TVShowIdentityEstablished = False
        Try
            If DBElement.IsOnline OrElse FileUtils.Common.CheckOnlineStatus_TVShow(DBElement, showMessage) Then
            Dim modules = externalScrapersModules_Data_TV.Where(Function(e) e.ProcessorModule.ScraperEnabled).
                OrderBy(Function(e) e.ModuleOrder).Select(Function(e) e.ProcessorModule).ToArray()
            Dim ret As Interfaces.ModuleResult_Data_TVShow
            Dim ScrapedList As New List(Of MediaContainers.TVShow)
            Dim retrievalFailed As Boolean = False
            Dim failureAffectsEpisodeText As Boolean
            Dim confirmedShowOnly = cancellationPending IsNot Nothing AndAlso ScrapeModifiers.MainNFO AndAlso
                Not ScrapeModifiers.DoSearch AndAlso Not ScrapeModifiers.withEpisodes AndAlso Not ScrapeModifiers.withSeasons
            Dim parallelShow = confirmedShowOnly AndAlso Master.eSettings.TVScraperParallel AndAlso
                ScrapeOptions.bMainRating AndAlso Not ScrapeOptions.bMainUserRating
            Dim parallelCatalog = cancellationPending IsNot Nothing AndAlso Master.eSettings.TVScraperParallel AndAlso
                Not ScrapeModifiers.DoSearch AndAlso ScrapeModifiers.withEpisodes AndAlso ScrapeModifiers.EpisodeNFO AndAlso
                DBElement.Ordering = Enums.EpisodeOrdering.Standard AndAlso
                DBElement.TVShow.UniqueIDs.TVDbId > 0 AndAlso DBElement.TVShow.UniqueIDs.TMDbId > 0
            Dim previewSources As List(Of (Name As String, Priority As Integer, Show As MediaContainers.TVShow)) = Nothing
            Dim useMergePreview = Master.eSettings.TVShowScraperMergePreview
            Dim applyVerifiedMerge = Master.eSettings.TVShowScraperApplyVerifiedMerge AndAlso Not ScrapeModifiers.DoSearch
            If (useMergePreview OrElse applyVerifiedMerge) AndAlso ScrapeModifiers.MainNFO AndAlso
                Not ScrapeModifiers.withEpisodes AndAlso Not ScrapeModifiers.withSeasons Then
                previewSources = New List(Of (Name As String, Priority As Integer, Show As MediaContainers.TVShow))
            End If

            While Not ModulesLoaded
                Application.DoEvents()
            End While
            If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled

            'clean DBTV if the tv show is to be changed. For this, all existing (incorrect) information must be deleted and the images triggers set to remove.
            If (ScrapeType = Enums.ScrapeType.SingleScrape OrElse ScrapeType = Enums.ScrapeType.SingleAuto) AndAlso ScrapeModifiers.DoSearch Then
                DBElement.ExtrafanartsPath = String.Empty
                DBElement.ImagesContainer = New MediaContainers.ImagesContainer
                DBElement.NfoPath = String.Empty
                DBElement.Seasons.Clear()
                DBElement.Theme = New MediaContainers.MediaFile
                DBElement.TVShow = New MediaContainers.TVShow With {
                    .Title = StringUtils.FilterTitleFromPath_TVShow(DBElement.ShowPath)
                }

                For Each sEpisode As Database.DBElement In DBElement.Episodes
                    Dim iEpisode As Integer = sEpisode.TVEpisode.Episode
                    Dim iSeason As Integer = sEpisode.TVEpisode.Season
                    Dim strAired As String = sEpisode.TVEpisode.Aired
                    sEpisode.ImagesContainer = New MediaContainers.ImagesContainer
                    sEpisode.NfoPath = String.Empty
                    sEpisode.TVEpisode = New MediaContainers.EpisodeDetails With {
                        .Aired = strAired, .DateAdded = sEpisode.TVEpisode.DateAdded, .Episode = iEpisode, .LastPlayed = sEpisode.TVEpisode.LastPlayed,
                        .Playcount = sEpisode.TVEpisode.Playcount, .Season = iSeason}
                    sEpisode.TVEpisode.VideoSource = sEpisode.VideoSource
                Next
            End If

            'create a clone of DBTV
            Dim oShow As Database.DBElement = CType(DBElement.CloneDeep, Database.DBElement)

            If modules.Length = 0 Then
                logger.Warn("[ModulesManager] [ScrapeData_TVShow] [Abort] No scrapers enabled")
            Else
                Dim pending As New Queue(Of Interfaces.ModuleResult_Data_TVShow)
                For index = 0 To modules.Length - 1
                    If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled
                    Dim provider = modules(index)
                    logger.Trace("[ModulesManager] [ScrapeData_TVShow] [Using] {0}", provider.ModuleName)
                    If pending.Count = 0 AndAlso parallelShow AndAlso index + 1 < modules.Length Then
                        pending = FetchTVShowBatch(provider, modules(index + 1), oShow, ScrapeOptions, cancellationPending)
                    ElseIf pending.Count = 0 AndAlso parallelCatalog AndAlso index + 1 < modules.Length AndAlso
                        DBElement.TVShow.UniqueIDs.TVDbId = oShow.TVShow.UniqueIDs.TVDbId AndAlso
                        DBElement.TVShow.UniqueIDs.TMDbId = oShow.TVShow.UniqueIDs.TMDbId Then
                        pending = FetchTVShowEpisodeCatalogBatch(provider, modules(index + 1), oShow,
                            ScrapeModifiers, ScrapeOptions, cancellationPending)
                    End If

                    If pending.Count > 0 Then
                        ret = pending.Dequeue()
                    Else
                        If If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled
                        Dim fetch = If(confirmedShowOnly, PrepareConfirmedTVShowFetch(provider, oShow, ScrapeOptions, cancellationPending), Nothing)
                        If fetch IsNot Nothing Then
                            ret = FetchTVShowMetadata(provider.ModuleName, fetch, cancellationPending)
                        Else
                            AddHandler provider.ScraperEvent, AddressOf Handler_ScraperEvent_TV
                            Try
                                Dim cancellable = TryCast(provider, Interfaces.CancellableTVMetadataProvider)
                                ret = If(cancellable IsNot Nothing AndAlso cancellationPending IsNot Nothing,
                                         cancellable.ScrapeTVShow(oShow, ScrapeModifiers, ScrapeType, ScrapeOptions, cancellationPending),
                                         provider.Scraper_TVShow(oShow, ScrapeModifiers, ScrapeType, ScrapeOptions))
                            Finally
                                RemoveHandler provider.ScraperEvent, AddressOf Handler_ScraperEvent_TV
                            End Try
                        End If
                    End If

                    If ret.Cancelled OrElse If(cancellationPending?.Invoke(), False) Then
                        logger.Trace("[ModulesManager] [ScrapeData_TVShow] Cancelled during provider retrieval")
                        Return MetadataScrapeOutcome.Cancelled
                    End If
                    If ret.CompleteSerial IsNot Nothing Then
                        ret = FetchTVShowMetadata(provider.ModuleName, ret.CompleteSerial, cancellationPending)
                        If ret.Cancelled OrElse cancellationPending() Then Return MetadataScrapeOutcome.Cancelled
                    End If
                    If ret.CompleteCatalogSerial IsNot Nothing Then
                        Dim complete = ret.CompleteCatalogSerial
                        ret = FetchTVShowMetadata(provider.ModuleName, Function() complete(oShow.TVShow.UniqueIDs), cancellationPending)
                        If ret.Cancelled OrElse cancellationPending() Then Return MetadataScrapeOutcome.Cancelled
                    End If
                    retrievalFailed = retrievalFailed OrElse ret.RetrievalFailed
                    failureAffectsEpisodeText = failureAffectsEpisodeText OrElse
                        (ret.RetrievalFailed AndAlso (ret.Result IsNot Nothing OrElse ret.breakChain))

                    If ret.Result IsNot Nothing Then
                        ScrapedList.Add(ret.Result)

                        previewSources?.Add((provider.ModuleName, index + 1, ret.Result))

                        'set new informations for following scrapers
                        If ret.Result.UniqueIDsSpecified Then
                            oShow.TVShow.UniqueIDs.AddRange(ret.Result.UniqueIDs)
                            ScrapeModifiers.TVShowIdentityEstablished = True
                        End If
                        If ret.Result.OriginalTitleSpecified Then
                            oShow.TVShow.OriginalTitle = ret.Result.OriginalTitle
                        End If
                        If ret.Result.TitleSpecified Then
                            oShow.TVShow.Title = ret.Result.Title
                        End If
                    End If
                    If ret.breakChain Then Exit For
                Next

                'Merge scraperresults considering global datascraper settings
                Dim preview = TVShowMergePreview.TryCapture(DBElement.TVShow, DBElement.Language, ScrapeOptions, previewSources)
                Dim allowEpisodeText = ScrapeModifiers.EpisodeNFO AndAlso Not ScrapeModifiers.DoSearch AndAlso Not failureAffectsEpisodeText
                DBElement = NFO.MergeDataScraperResults_TV(DBElement, ScrapedList, ScrapeType, ScrapeOptions, ScrapeModifiers.withEpisodes,
                    allowEpisodeText, cancellationPending)
                If ScrapeModifiers.withEpisodes AndAlso If(cancellationPending?.Invoke(), False) Then Return MetadataScrapeOutcome.Cancelled
                If useMergePreview Then preview?.LogComparison(DBElement.TVShow)
                If applyVerifiedMerge AndAlso Not retrievalFailed AndAlso Not If(cancellationPending?.Invoke(), False) Then
                    preview?.ApplyVerifiedText(DBElement.TVShow)
                End If

                'create cache paths for Actor Thumbs
                DBElement.TVShow.CreateCachePaths_ActorsThumbs()
                If ScrapeModifiers.withEpisodes Then
                    For Each tEpisode As Database.DBElement In DBElement.Episodes
                        tEpisode.TVEpisode.CreateCachePaths_ActorsThumbs()
                    Next
                End If
            End If

            Return CompleteMetadataScrape("ScrapeData_TVShow", ScrapedList.Count, retrievalFailed)
            Else
                logger.Trace(String.Format("[ModulesManager] [ScrapeData_TVShow] [Abort] [Offline] {0}", DBElement.TVShow.Title))
                Return MetadataScrapeOutcome.Offline
            End If
        Finally
            ScrapeModifiers.TVShowIdentityEstablished = False
            logger.Trace("[ModulesManager] [ScrapeData_TVShow] elapsedMs={0}", elapsed.ElapsedMilliseconds)
        End Try
    End Function

    Private Shared Function FetchTVChildBatch(Of T As Structure)(kind As String, firstName As String, secondName As String,
                                                                   prepareFirst As Func(Of Func(Of T)), prepareSecond As Func(Of Func(Of T)),
                                                                   cancelled As Func(Of T), failed As Func(Of T),
                                                                   cancellationPending As Func(Of Boolean)) As Queue(Of T)
        Dim empty As New Queue(Of T)
        Dim first As Func(Of T)
        Dim second As Func(Of T)
        Try
            If cancellationPending() Then Return empty
            first = prepareFirst()
            If first Is Nothing Then Return empty
            second = prepareSecond()
            If second Is Nothing Then Return empty
        Catch ex As Exception
            logger.Warn("[ModulesManager] [{0}] Parallel preparation failed: {1}", kind, ex.GetType().Name)
            Return empty
        End Try
        If cancellationPending() Then Return empty

        logger.Trace("[ModulesManager] [{0}] Fetching metadata concurrently: {1}, {2}", kind, firstName, secondName)
        Dim tasks = {
            Task.Run(Function() FetchTVChildMetadata(kind, firstName, first, cancelled, failed, cancellationPending)),
            Task.Run(Function() FetchTVChildMetadata(kind, secondName, second, cancelled, failed, cancellationPending))
        }
        Return New Queue(Of T)(Task.WhenAll(tasks).GetAwaiter().GetResult())
    End Function

    Private Shared Function FetchTVChildMetadata(Of T As Structure)(kind As String, name As String, fetch As Func(Of T),
                                                                        cancelled As Func(Of T), failed As Func(Of T),
                                                                        cancellationPending As Func(Of Boolean)) As T
        Do
            If cancellationPending() Then Return cancelled()
        Loop Until TVMetadataFetchSlots.Wait(50)
        Try
            If cancellationPending() Then Return cancelled()
            Return fetch()
        Catch ex As Exception
            If cancellationPending() Then Return cancelled()
            logger.Warn("[ModulesManager] [{0}] {1} failed: {2}", kind, name, ex.GetBaseException().GetType().Name)
            Return failed()
        Finally
            TVMetadataFetchSlots.Release()
        End Try
    End Function

    Private Shared Function PrepareConfirmedTVShowFetch(provider As Interfaces.ScraperModule_Data_TV, show As Database.DBElement,
                                                        options As Structures.ScrapeOptions, cancellationPending As Func(Of Boolean)) As Func(Of Interfaces.ModuleResult_Data_TVShow)
        Dim confirmed = TryCast(provider, Interfaces.TVShowMetadataByConfirmedId)
        If confirmed Is Nothing Then Return Nothing
        Try
            Return confirmed.PrepareConfirmedTVShowFetch(show.TVShow.UniqueIDs, show.Language, options, cancellationPending)
        Catch ex As Exception
            logger.Warn("[ModulesManager] [ScrapeData_TVShow] {0} preparation failed: {1}", provider.ModuleName, ex.GetType().Name)
            Return Nothing
        End Try
    End Function

    Private Shared Function FetchTVShowBatch(first As Interfaces.ScraperModule_Data_TV, second As Interfaces.ScraperModule_Data_TV,
                                             show As Database.DBElement, options As Structures.ScrapeOptions,
                                             cancellationPending As Func(Of Boolean)) As Queue(Of Interfaces.ModuleResult_Data_TVShow)
        Dim results As New Queue(Of Interfaces.ModuleResult_Data_TVShow)
        Dim firstRatings = TryCast(first, Interfaces.TVShowPublicRatingsByConfirmedIds)
        Dim secondRatings = TryCast(second, Interfaces.TVShowPublicRatingsByConfirmedIds)
        Dim secondMetadata = TypeOf second Is Interfaces.TVShowMetadataByConfirmedId
        Dim ids = show.TVShow.UniqueIDs
        ' Only a ratings-only predecessor leaves the next provider's identity and title inputs unchanged.
        If firstRatings Is Nothing OrElse (secondRatings Is Nothing AndAlso Not secondMetadata) OrElse first Is second OrElse
            Not System.Text.RegularExpressions.Regex.IsMatch(If(ids.IMDbId, ""), "\Att[0-9]{7,}\z", System.Text.RegularExpressions.RegexOptions.IgnoreCase) Then Return results

        Dim jobs As (Name As String, Fetch As Func(Of Interfaces.ModuleResult_Data_TVShow))()
        Try
            Dim firstFetch = firstRatings.PrepareTVShowRatingsFetch(ids, options, cancellationPending)
            If firstFetch Is Nothing Then Return results
            Dim secondFetch = If(secondMetadata, PrepareConfirmedTVShowFetch(second, show, options, cancellationPending),
                                 secondRatings.PrepareTVShowRatingsFetch(ids, options, cancellationPending))
            If secondFetch Is Nothing Then Return results
            jobs = {(first.ModuleName, firstFetch), (second.ModuleName, secondFetch)}
        Catch ex As Exception
            logger.Warn("[ModulesManager] [ScrapeData_TVShow] Parallel ratings preparation failed: {0}", ex.GetType().Name)
            Return results
        End Try

        If cancellationPending() Then Return results
        logger.Trace("[ModulesManager] [ScrapeData_TVShow] Fetching show {0} concurrently: {1}, {2}",
                     If(secondMetadata, "metadata", "ratings"), first.ModuleName, second.ModuleName)
        Dim tasks = jobs.Select(Function(job) Task.Run(Function() FetchTVShowMetadata(job.Name, job.Fetch, cancellationPending))).ToArray()
        ' Drain both operations before merging in the configured order or observing cancellation.
        Return New Queue(Of Interfaces.ModuleResult_Data_TVShow)(Task.WhenAll(tasks).GetAwaiter().GetResult())
    End Function

    Private Shared Function FetchTVShowMetadata(name As String, fetch As Func(Of Interfaces.ModuleResult_Data_TVShow),
                                                cancellationPending As Func(Of Boolean)) As Interfaces.ModuleResult_Data_TVShow
        Do
            If cancellationPending() Then Return New Interfaces.ModuleResult_Data_TVShow With {.Cancelled = True}
        Loop Until TVMetadataFetchSlots.Wait(50)
        Try
            If cancellationPending() Then Return New Interfaces.ModuleResult_Data_TVShow With {.Cancelled = True}
            Return fetch()
        Catch ex As Exception
            logger.Warn("[ModulesManager] [ScrapeData_TVShow] {0} failed: {1}", name, ex.GetBaseException().GetType().Name)
            Return New Interfaces.ModuleResult_Data_TVShow With {.RetrievalFailed = True}
        Finally
            TVMetadataFetchSlots.Release()
        End Try
    End Function

    Private Shared Function FetchTVShowEpisodeCatalogBatch(first As Interfaces.ScraperModule_Data_TV, second As Interfaces.ScraperModule_Data_TV,
                                                           show As Database.DBElement, modifiers As Structures.ScrapeModifiers,
                                                           options As Structures.ScrapeOptions,
                                                           cancellationPending As Func(Of Boolean)) As Queue(Of Interfaces.ModuleResult_Data_TVShow)
        Dim results As New Queue(Of Interfaces.ModuleResult_Data_TVShow)
        Dim leader = TryCast(first, Interfaces.TVShowEpisodeCatalogByConfirmedId)
        Dim follower = TryCast(second, Interfaces.TVShowEpisodeCatalogByConfirmedId)
        If leader Is Nothing OrElse follower Is Nothing OrElse first Is second OrElse Not leader.CanLeadEpisodeCatalogBatch Then Return results

        Dim leaderFinished As Integer
        Dim reserveSecond As Func(Of IDisposable) =
            Function()
                If Volatile.Read(leaderFinished) = 0 OrElse Not TVMetadataFetchSlots.Wait(0) Then Return Nothing
                Return New TVMetadataSlotLease()
            End Function
        Dim firstFetch As Func(Of Interfaces.ModuleResult_Data_TVShow)
        Dim secondFetch As Func(Of Interfaces.ModuleResult_Data_TVShow)
        Try
            firstFetch = leader.PrepareConfirmedEpisodeCatalogFetch(show.TVShow.UniqueIDs, show.Language, modifiers, options,
                cancellationPending, Function() Nothing)
            If firstFetch Is Nothing Then Return results
            secondFetch = follower.PrepareConfirmedEpisodeCatalogFetch(show.TVShow.UniqueIDs, show.Language, modifiers, options,
                cancellationPending, reserveSecond)
            If secondFetch Is Nothing Then Return results
        Catch ex As Exception
            logger.Warn("[ModulesManager] [ScrapeData_TVShow] Parallel episode catalog preparation failed: {0}", ex.GetType().Name)
            Return results
        End Try
        If cancellationPending() Then Return results

        logger.Trace("[ModulesManager] [ScrapeData_TVShow] Fetching episode catalogs concurrently: {0}, {1}", first.ModuleName, second.ModuleName)
        Dim firstTask = Task.Run(
            Function()
                Try
                    Return FetchTVShowMetadata(first.ModuleName, firstFetch, cancellationPending)
                Finally
                    Volatile.Write(leaderFinished, 1)
                End Try
            End Function)
        Dim secondTask = Task.Run(Function() FetchTVShowMetadata(second.ModuleName, secondFetch, cancellationPending))
        Return New Queue(Of Interfaces.ModuleResult_Data_TVShow)(Task.WhenAll(firstTask, secondTask).GetAwaiter().GetResult())
    End Function

    Private NotInheritable Class TVMetadataSlotLease
        Implements IDisposable

        Public Sub Dispose() Implements IDisposable.Dispose
            TVMetadataFetchSlots.Release()
        End Sub
    End Class
    ''' <summary>
    ''' Request that enabled movie image scrapers perform their functions on the supplied movie
    ''' </summary>
    ''' <param name="DBElement">Movie to be scraped. Scraper will directly manipulate this structure</param>
    ''' <param name="ImagesContainer">Container of images that the scraper should add to</param>
    ''' <returns><c>True</c> if one of the scrapers was cancelled</returns>
    ''' <remarks>Note that if no movie scrapers are enabled, a silent warning is generated.</remarks>
    Public Function ScrapeImage_Movie(ByRef DBElement As Database.DBElement, ByRef ImagesContainer As MediaContainers.SearchResultsContainer, ByVal ScrapeModifiers As Structures.ScrapeModifiers, ByVal showMessage As Boolean) As Boolean
        Return ScrapeImage_Movie(DBElement, ImagesContainer, ScrapeModifiers, showMessage, Nothing)
    End Function

    Public Function ScrapeImage_Movie(ByRef DBElement As Database.DBElement, ByRef ImagesContainer As MediaContainers.SearchResultsContainer,
                                      ByVal ScrapeModifiers As Structures.ScrapeModifiers, ByVal showMessage As Boolean,
                                      cancellationPending As Func(Of Boolean)) As Boolean
        If If(cancellationPending?.Invoke(), False) Then Return True
        logger.Trace(String.Format("[ModulesManager] [ScrapeImage_Movie] [Start] {0}", DBElement.Filename))
        If DBElement.IsOnline OrElse FileUtils.Common.CheckOnlineStatus_Movie(DBElement, showMessage) Then
            Dim modules As IEnumerable(Of _externalScraperModuleClass_Image_Movie) = externalScrapersModules_Image_Movie.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
            Dim ret As Interfaces.ModuleResult

            While Not ModulesLoaded
                Application.DoEvents()
            End While

            If (modules.Count() <= 0) Then
                logger.Warn("[ModulesManager] [ScrapeImage_Movie] [Abort] No scrapers enabled")
            Else
                For Each _externalScraperModule As _externalScraperModuleClass_Image_Movie In modules
                    If If(cancellationPending?.Invoke(), False) Then Return True
                    logger.Trace(String.Format("[ModulesManager] [ScrapeImage_Movie] [Using] {0}", _externalScraperModule.ProcessorModule.ModuleName))
                    If QueryScraperCapabilities_Image_Movie(_externalScraperModule, ScrapeModifiers) Then
                        AddHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_Movie
                        Dim aContainer As New MediaContainers.SearchResultsContainer
                        Dim timing = If(logger.IsTraceEnabled, Diagnostics.Stopwatch.StartNew(), Nothing)
                        Dim cancellable = TryCast(_externalScraperModule.ProcessorModule, Interfaces.CancellableArtworkProvider)
                        Try
                            ret = If(cancellable IsNot Nothing AndAlso cancellationPending IsNot Nothing,
                                     cancellable.ScrapeArtwork(DBElement, aContainer, ScrapeModifiers, cancellationPending),
                                     _externalScraperModule.ProcessorModule.Scraper(DBElement, aContainer, ScrapeModifiers))
                        Finally
                            RemoveHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_Movie
                        End Try
                        If If(cancellationPending?.Invoke(), False) OrElse (cancellable IsNot Nothing AndAlso ret.Cancelled) Then Return True
                        If timing IsNot Nothing Then
                            logger.Trace("[ImageCache] Movie candidate provider={0}; elapsedMs={1}",
                                         _externalScraperModule.ProcessorModule.ModuleName, timing.ElapsedMilliseconds)
                        End If
                        If aContainer IsNot Nothing Then
                            ImagesContainer.MainBanners.AddRange(aContainer.MainBanners)
                            ImagesContainer.MainCharacterArts.AddRange(aContainer.MainCharacterArts)
                            ImagesContainer.MainClearArts.AddRange(aContainer.MainClearArts)
                            ImagesContainer.MainClearLogos.AddRange(aContainer.MainClearLogos)
                            ImagesContainer.MainDiscArts.AddRange(aContainer.MainDiscArts)
                            ImagesContainer.MainFanarts.AddRange(aContainer.MainFanarts)
                            ImagesContainer.MainLandscapes.AddRange(aContainer.MainLandscapes)
                            ImagesContainer.MainPosters.AddRange(aContainer.MainPosters)
                        End If
                        If ret.breakChain Then Exit For
                    End If
                Next

                'sorting
                ImagesContainer.SortAndFilter(DBElement)

                'create cache paths
                ImagesContainer.CreateCachePaths(DBElement)
            End If

            logger.Trace(String.Format("[ModulesManager] [ScrapeImage_Movie] [Done] {0}", DBElement.Filename))
            Return ret.Cancelled
        Else
            logger.Trace(String.Format("[ModulesManager] [ScrapeImage_Movie] [Abort] [Offline] {0}", DBElement.Filename))
            Return True 'Cancelled
        End If
    End Function
    ''' <summary>
    ''' Request that enabled movieset image scrapers perform their functions on the supplied movie
    ''' </summary>
    ''' <param name="DBElement">Movieset to be scraped. Scraper will directly manipulate this structure</param>
    ''' <param name="ImagesContainer">Container of images that the scraper should add to</param>
    ''' <returns><c>True</c> if one of the scrapers was cancelled</returns>
    ''' <remarks>Note that if no movie scrapers are enabled, a silent warning is generated.</remarks>
    Public Function ScrapeImage_MovieSet(ByRef DBElement As Database.DBElement, ByRef ImagesContainer As MediaContainers.SearchResultsContainer, ByVal ScrapeModifiers As Structures.ScrapeModifiers, Optional cancellationPending As Func(Of Boolean) = Nothing) As Boolean
        logger.Trace(String.Format("[ModulesManager] [ScrapeImage_MovieSet] [Start] {0}", DBElement.MovieSet.Title))
        Dim modules As IEnumerable(Of _externalScraperModuleClass_Image_MovieSet) = externalScrapersModules_Image_MovieSet.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
        Dim ret As Interfaces.ModuleResult

        While Not ModulesLoaded
            Application.DoEvents()
        End While

        If (modules.Count() <= 0) Then
            logger.Warn("[ModulesManager] [ScrapeImage_MovieSet] [Abort] No scrapers enabled")
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Image_MovieSet In modules
                If If(cancellationPending?.Invoke(), False) Then Return True
                logger.Trace(String.Format("[ModulesManager] [ScrapeImage_MovieSet] [Using] {0}", _externalScraperModule.ProcessorModule.ModuleName))
                If QueryScraperCapabilities_Image_MovieSet(_externalScraperModule, ScrapeModifiers) Then
                    AddHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_MovieSet
                    Dim aContainer As New MediaContainers.SearchResultsContainer
                    Dim cancellable = TryCast(_externalScraperModule.ProcessorModule, Interfaces.CancellableArtworkProvider)
                    Try
                        ret = If(cancellable IsNot Nothing AndAlso cancellationPending IsNot Nothing,
                                 cancellable.ScrapeArtwork(DBElement, aContainer, ScrapeModifiers, cancellationPending),
                                 _externalScraperModule.ProcessorModule.Scraper(DBElement, aContainer, ScrapeModifiers))
                    Finally
                        RemoveHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_MovieSet
                    End Try
                    If If(cancellationPending?.Invoke(), False) Then Return True
                    If aContainer IsNot Nothing Then
                        ImagesContainer.MainBanners.AddRange(aContainer.MainBanners)
                        ImagesContainer.MainCharacterArts.AddRange(aContainer.MainCharacterArts)
                        ImagesContainer.MainClearArts.AddRange(aContainer.MainClearArts)
                        ImagesContainer.MainClearLogos.AddRange(aContainer.MainClearLogos)
                        ImagesContainer.MainDiscArts.AddRange(aContainer.MainDiscArts)
                        ImagesContainer.MainFanarts.AddRange(aContainer.MainFanarts)
                        ImagesContainer.MainKeyarts.AddRange(aContainer.MainKeyarts)
                        ImagesContainer.MainLandscapes.AddRange(aContainer.MainLandscapes)
                        ImagesContainer.MainPosters.AddRange(aContainer.MainPosters)
                    End If
                    If ret.breakChain Then Exit For
                End If
            Next

            'sorting
            ImagesContainer.SortAndFilter(DBElement)

            'create cache paths
            ImagesContainer.CreateCachePaths(DBElement)
        End If

        logger.Trace(String.Format("[ModulesManager] [ScrapeImage_MovieSet] [Done] {0}", DBElement.MovieSet.Title))
        Return ret.Cancelled
    End Function
    ''' <summary>
    ''' Request that enabled tv image scrapers perform their functions on the supplied movie
    ''' </summary>
    ''' <param name="DBElement">TV Show to be scraped. Scraper will directly manipulate this structure</param>
    ''' <param name="ScrapeModifiers">What kind of image is being scraped (poster, fanart, etc)</param>
    ''' <param name="ImagesContainer">Container of images that the scraper should add to</param>
    ''' <returns><c>True</c> if one of the scrapers was cancelled</returns>
    ''' <remarks>Note that if no movie scrapers are enabled, a silent warning is generated.</remarks>
    Public Function ScrapeImage_TV(ByRef DBElement As Database.DBElement, ByRef ImagesContainer As MediaContainers.SearchResultsContainer, ByVal ScrapeModifiers As Structures.ScrapeModifiers, ByVal showMessage As Boolean) As Boolean
        Return ScrapeImage_TV(DBElement, ImagesContainer, ScrapeModifiers, showMessage, Nothing)
    End Function

    Public Function ScrapeImage_TV(ByRef DBElement As Database.DBElement, ByRef ImagesContainer As MediaContainers.SearchResultsContainer,
                                   ByVal ScrapeModifiers As Structures.ScrapeModifiers, ByVal showMessage As Boolean,
                                   cancellationPending As Func(Of Boolean)) As Boolean
        If If(cancellationPending?.Invoke(), False) Then Return True
        logger.Trace(String.Format("[ModulesManager] [ScrapeImage_TV] [Start] {0}", DBElement.TVShow.Title))
        If DBElement.IsOnline OrElse FileUtils.Common.CheckOnlineStatus_TVShow(DBElement, showMessage) Then
            Dim modules As IEnumerable(Of _externalScraperModuleClass_Image_TV) = externalScrapersModules_Image_TV.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
            Dim ret As Interfaces.ModuleResult

            While Not ModulesLoaded
                Application.DoEvents()
            End While

            'workaround to get MainFanarts for AllSeasonsFanarts, EpisodeFanarts and SeasonFanarts,
            'also get MainBanners, MainLandscapes and MainPosters for AllSeasonsBanners, AllSeasonsLandscapes and AllSeasonsPosters
            If ScrapeModifiers.AllSeasonsBanner Then
                ScrapeModifiers.MainBanner = True
                ScrapeModifiers.SeasonBanner = True
            End If
            If ScrapeModifiers.AllSeasonsFanart Then
                ScrapeModifiers.MainFanart = True
                ScrapeModifiers.SeasonFanart = True
            End If
            If ScrapeModifiers.AllSeasonsLandscape Then
                ScrapeModifiers.MainLandscape = True
                ScrapeModifiers.SeasonLandscape = True
            End If
            If ScrapeModifiers.AllSeasonsPoster Then
                ScrapeModifiers.MainPoster = True
                ScrapeModifiers.SeasonPoster = True
            End If
            If ScrapeModifiers.EpisodeFanart Then
                ScrapeModifiers.MainFanart = True
            End If
            If ScrapeModifiers.MainExtrafanarts Then
                ScrapeModifiers.MainFanart = True
            End If
            If ScrapeModifiers.MainExtrathumbs Then
                ScrapeModifiers.MainFanart = True
            End If
            If ScrapeModifiers.SeasonFanart Then
                ScrapeModifiers.MainFanart = True
            End If

            If (modules.Count() <= 0) Then
                logger.Warn("[ModulesManager] [ScrapeImage_TV] [Abort] No scrapers enabled")
            Else
                For Each _externalScraperModule As _externalScraperModuleClass_Image_TV In modules
                    If If(cancellationPending?.Invoke(), False) Then Return True
                    logger.Trace(String.Format("[ModulesManager] [ScrapeImage_TV] [Using] {0}", _externalScraperModule.ProcessorModule.ModuleName))
                    If QueryScraperCapabilities_Image_TV(_externalScraperModule, ScrapeModifiers) Then
                        AddHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_TV
                        Dim aContainer As New MediaContainers.SearchResultsContainer
                        Dim cancellable = TryCast(_externalScraperModule.ProcessorModule, Interfaces.CancellableArtworkProvider)
                        Try
                            ret = If(cancellable IsNot Nothing AndAlso cancellationPending IsNot Nothing,
                                     cancellable.ScrapeArtwork(DBElement, aContainer, ScrapeModifiers, cancellationPending),
                                     _externalScraperModule.ProcessorModule.Scraper(DBElement, aContainer, ScrapeModifiers))
                        Finally
                            RemoveHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_TV
                        End Try
                        If If(cancellationPending?.Invoke(), False) OrElse (cancellable IsNot Nothing AndAlso ret.Cancelled) Then Return True
                        If aContainer IsNot Nothing Then
                            ImagesContainer.EpisodeFanarts.AddRange(aContainer.EpisodeFanarts)
                            ImagesContainer.EpisodePosters.AddRange(aContainer.EpisodePosters)
                            ImagesContainer.SeasonBanners.AddRange(aContainer.SeasonBanners)
                            ImagesContainer.SeasonFanarts.AddRange(aContainer.SeasonFanarts)
                            ImagesContainer.SeasonLandscapes.AddRange(aContainer.SeasonLandscapes)
                            ImagesContainer.SeasonPosters.AddRange(aContainer.SeasonPosters)
                            ImagesContainer.MainBanners.AddRange(aContainer.MainBanners)
                            ImagesContainer.MainCharacterArts.AddRange(aContainer.MainCharacterArts)
                            ImagesContainer.MainClearArts.AddRange(aContainer.MainClearArts)
                            ImagesContainer.MainClearLogos.AddRange(aContainer.MainClearLogos)
                            ImagesContainer.MainFanarts.AddRange(aContainer.MainFanarts)
                            ImagesContainer.MainKeyarts.AddRange(aContainer.MainKeyarts)
                            ImagesContainer.MainLandscapes.AddRange(aContainer.MainLandscapes)
                            ImagesContainer.MainPosters.AddRange(aContainer.MainPosters)
                        End If
                        If ret.breakChain Then Exit For
                    End If
                Next

                'sorting
                ImagesContainer.SortAndFilter(DBElement)

                'create cache paths
                ImagesContainer.CreateCachePaths(DBElement)
            End If

            logger.Trace(String.Format("[ModulesManager] [ScrapeImage_TV] [Done] {0}", DBElement.TVShow.Title))
            Return ret.Cancelled
        Else
            logger.Trace(String.Format("[ModulesManager] [ScrapeImage_Movie] [Abort] [Offline] {0}", DBElement.Filename))
            Return True 'Cancelled
        End If
    End Function
    ''' <summary>
    ''' Request that enabled movie theme scrapers perform their functions on the supplied movie
    ''' </summary>
    ''' <param name="DBElement">Movie to be scraped. Scraper will directly manipulate this structure</param>
    ''' <param name="Type">NOT ACTUALLY USED!</param>
    ''' <param name="ThemeList">List of Theme objects that the scraper will append to.</param>
    ''' <returns><c>True</c> if one of the scrapers was cancelled</returns>
    ''' <remarks></remarks>
    Public Function ScrapeTheme_Movie(ByRef DBElement As Database.DBElement, ByVal Type As Enums.ModifierType, ByRef ThemeList As List(Of MediaContainers.MediaFile)) As Boolean
        Return ScrapeTheme_Movie(DBElement, Type, ThemeList, Nothing)
    End Function

    Public Function ScrapeTheme_Movie(ByRef DBElement As Database.DBElement, ByVal Type As Enums.ModifierType, ByRef ThemeList As List(Of MediaContainers.MediaFile), cancellationPending As Func(Of Boolean)) As Boolean
        logger.Trace(String.Format("[ModulesManager] [ScrapeTheme_Movie] [Start] {0}", DBElement.Filename))
        Dim modules As IEnumerable(Of _externalScraperModuleClass_Theme_Movie) = externalScrapersModules_Theme_Movie.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
        Dim ret As Interfaces.ModuleResult

        While Not ModulesLoaded
            If If(cancellationPending?.Invoke(), False) Then Return True
            Application.DoEvents()
        End While

        If (modules.Count <= 0) Then
            logger.Warn("[ModulesManager] [ScrapeTheme_Movie] [Abort] No scrapers enabled")
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Theme_Movie In modules
                If If(cancellationPending?.Invoke(), False) Then Return True
                Dim provider = _externalScraperModule.ProcessorModule
                Dim cancellable = TryCast(provider, Interfaces.CancellableThemeProvider)
                logger.Trace(String.Format("[ModulesManager] [ScrapeTheme_Movie] [Using] {0}", _externalScraperModule.ProcessorModule.ModuleName))
                AddHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_Movie
                Dim aList As New List(Of MediaContainers.MediaFile)
                Try
                    ret = If(cancellable IsNot Nothing AndAlso cancellationPending IsNot Nothing,
                             cancellable.ScrapeTheme(DBElement, Type, aList, cancellationPending),
                             provider.Scraper(DBElement, Type, aList))
                Catch ex As OperationCanceledException When If(cancellationPending?.Invoke(), False)
                    Return True
                Finally
                    RemoveHandler provider.ScraperEvent, AddressOf Handler_ScraperEvent_Movie
                End Try
                If ret.Cancelled OrElse If(cancellationPending?.Invoke(), False) Then Return True
                If aList IsNot Nothing Then
                    For Each tItem In aList
                        tItem.Streams.BuildStreamVariants(True)
                    Next
                    ThemeList.AddRange(aList)
                End If
                If ret.breakChain Then Exit For
            Next
        End If
        logger.Trace(String.Format("[ModulesManager] [ScrapeTheme_Movie] [Done] {0}", DBElement.Filename))
        Return If(cancellationPending?.Invoke(), False)
    End Function
    ''' <summary>
    ''' Request that enabled tvshow theme scrapers perform their functions on the supplied tv show
    ''' </summary>
    ''' <param name="DBElement">TV Show to be scraped. Scraper will directly manipulate this structure</param>
    ''' <param name="Type">NOT ACTUALLY USED!</param>
    ''' <param name="ThemeList">List of Theme objects that the scraper will append to.</param>
    ''' <returns><c>True</c> if one of the scrapers was cancelled</returns>
    ''' <remarks></remarks>
    Public Function ScrapeTheme_TVShow(ByRef DBElement As Database.DBElement, ByVal Type As Enums.ModifierType, ByRef ThemeList As List(Of MediaContainers.MediaFile)) As Boolean
        Return ScrapeTheme_TVShow(DBElement, Type, ThemeList, Nothing)
    End Function

    Public Function ScrapeTheme_TVShow(ByRef DBElement As Database.DBElement, ByVal Type As Enums.ModifierType, ByRef ThemeList As List(Of MediaContainers.MediaFile), cancellationPending As Func(Of Boolean)) As Boolean
        logger.Trace(String.Format("[ModulesManager] [ScrapeTheme_TVShow] [Start] {0}", DBElement.TVShow.Title))
        Dim modules As IEnumerable(Of _externalScraperModuleClass_Theme_TV) = externalScrapersModules_Theme_TV.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
        Dim ret As Interfaces.ModuleResult

        While Not ModulesLoaded
            If If(cancellationPending?.Invoke(), False) Then Return True
            Application.DoEvents()
        End While

        If (modules.Count() <= 0) Then
            logger.Warn("[ModulesManager] [ScrapeTheme_TVShow] [Abort] No scrapers enabled")
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Theme_TV In modules
                If If(cancellationPending?.Invoke(), False) Then Return True
                Dim provider = _externalScraperModule.ProcessorModule
                Dim cancellable = TryCast(provider, Interfaces.CancellableThemeProvider)
                logger.Trace(String.Format("[ModulesManager] [ScrapeTheme_TVShow] [Using] {0}", _externalScraperModule.ProcessorModule.ModuleName))
                AddHandler _externalScraperModule.ProcessorModule.ScraperEvent, AddressOf Handler_ScraperEvent_TV
                Dim aList As New List(Of MediaContainers.MediaFile)
                Try
                    ret = If(cancellable IsNot Nothing AndAlso cancellationPending IsNot Nothing,
                             cancellable.ScrapeTheme(DBElement, Type, aList, cancellationPending),
                             provider.Scraper(DBElement, Type, aList))
                Catch ex As OperationCanceledException When If(cancellationPending?.Invoke(), False)
                    Return True
                Finally
                    RemoveHandler provider.ScraperEvent, AddressOf Handler_ScraperEvent_TV
                End Try
                If ret.Cancelled OrElse If(cancellationPending?.Invoke(), False) Then Return True
                If aList IsNot Nothing Then
                    For Each tItem In aList
                        tItem.Streams.BuildStreamVariants(True)
                    Next
                    ThemeList.AddRange(aList)
                End If
                If ret.breakChain Then Exit For
            Next
        End If
        logger.Trace(String.Format("[ModulesManager] [ScrapeTheme_TVShow] [Done] {0}", DBElement.TVShow.Title))
        Return If(cancellationPending?.Invoke(), False)
    End Function
    ''' <summary>
    ''' Request that enabled movie trailer scrapers perform their functions on the supplied movie
    ''' </summary>
    ''' <param name="DBElement">Movie to be scraped. Scraper will directly manipulate this structure</param>
    ''' <param name="Type">NOT ACTUALLY USED!</param>
    ''' <param name="TrailerList">List of Trailer objects that the scraper will append to. Note that only the URL is returned, 
    ''' not the full content of the trailer</param>
    ''' <returns><c>True</c> if one of the scrapers was cancelled</returns>
    ''' <remarks></remarks>
    Public Function ScrapeTrailer_Movie(ByRef DBElement As Database.DBElement, ByVal Type As Enums.ModifierType, ByRef TrailerList As List(Of MediaContainers.MediaFile)) As Boolean
        Return ScrapeTrailer_Movie(DBElement, Type, TrailerList, Nothing)
    End Function

    Public Function ScrapeTrailer_Movie(ByRef DBElement As Database.DBElement, ByVal Type As Enums.ModifierType,
                                        ByRef TrailerList As List(Of MediaContainers.MediaFile),
                                        cancellationPending As Func(Of Boolean)) As Boolean
        logger.Trace(String.Format("[ModulesManager] [ScrapeTrailer_Movie] [Start] {0}", DBElement.Filename))
        Dim modules As IEnumerable(Of _externalScraperModuleClass_Trailer_Movie) = externalScrapersModules_Trailer_Movie.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
        Dim ret As Interfaces.ModuleResult

        While Not ModulesLoaded
            If If(cancellationPending?.Invoke(), False) Then Return True
            Application.DoEvents()
        End While

        If (modules.Count <= 0) Then
            logger.Warn("[ModulesManager] [ScrapeTrailer_Movie] [Abort] No scrapers enabled")
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Trailer_Movie In modules
                If If(cancellationPending?.Invoke(), False) Then Return True
                Dim provider = _externalScraperModule.ProcessorModule
                Dim cancellable = TryCast(provider, Interfaces.CancellableMovieTrailerProvider)
                logger.Trace(String.Format("[ModulesManager] [ScrapeTrailer_Movie] [Using] {0}", provider.ModuleName))
                Dim aList As New List(Of MediaContainers.MediaFile)
                AddHandler provider.ScraperEvent, AddressOf Handler_ScraperEvent_Movie
                Try
                    If cancellable IsNot Nothing AndAlso cancellationPending IsNot Nothing Then
                        ret = cancellable.ScrapeMovieTrailers(DBElement, Type, aList, cancellationPending)
                    Else
                        'these providers fill their own list and only read the movie
                        Dim movie = DBElement
                        Dim found = CancellableWait.Run(
                            Function()
                                Dim list As New List(Of MediaContainers.MediaFile)
                                Return (Result:=provider.Scraper(movie, Type, list), List:=list)
                            End Function, cancellationPending)
                        ret = found.Result
                        aList = found.List
                    End If
                Catch ex As OperationCanceledException When If(cancellationPending?.Invoke(), False)
                    Return True
                Finally
                    RemoveHandler provider.ScraperEvent, AddressOf Handler_ScraperEvent_Movie
                End Try
                If ret.Cancelled OrElse If(cancellationPending?.Invoke(), False) Then Return True
                If aList IsNot Nothing Then
                    For Each tItem In aList
                        tItem.Streams.BuildStreamVariants()
                    Next
                    TrailerList.AddRange(aList)
                End If
                If ret.breakChain Then Exit For
            Next
        End If
        logger.Trace(String.Format("[ModulesManager] [ScrapeTrailer_Movie] [Done] {0}", DBElement.Filename))
        Return If(cancellationPending?.Invoke(), False)
    End Function

    Function ScraperWithCapabilityAnyEnabled_Image_Movie(ByVal ImageType As Enums.ModifierType) As Boolean
        Dim ret As Boolean = False
        While Not ModulesLoaded
            Application.DoEvents()
        End While
        For Each _externalScraperModule As _externalScraperModuleClass_Image_Movie In externalScrapersModules_Image_Movie.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
            Try
                ret = QueryScraperCapabilities_Image_Movie(_externalScraperModule, ImageType)
                If ret Then Exit For
            Catch ex As Exception
            End Try
        Next
        Return ret
    End Function

    Function ScraperWithCapabilityAnyEnabled_Image_MovieSet(ByVal ImageType As Enums.ModifierType) As Boolean
        Dim ret As Boolean = False
        While Not ModulesLoaded
            Application.DoEvents()
        End While
        For Each _externalScraperModule As _externalScraperModuleClass_Image_MovieSet In externalScrapersModules_Image_MovieSet.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
            Try
                ret = QueryScraperCapabilities_Image_MovieSet(_externalScraperModule, ImageType)
                If ret Then Exit For
            Catch ex As Exception
            End Try
        Next
        Return ret
    End Function

    Function ScraperWithCapabilityAnyEnabled_Image_TV(ByVal ImageType As Enums.ModifierType) As Boolean
        Dim ret As Boolean = False
        While Not ModulesLoaded
            Application.DoEvents()
        End While
        For Each _externalScraperModule As _externalScraperModuleClass_Image_TV In externalScrapersModules_Image_TV.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
            Try
                ret = QueryScraperCapabilities_Image_TV(_externalScraperModule, ImageType)
                If ret Then Exit For
            Catch ex As Exception
            End Try
        Next
        Return ret
    End Function

    Function ScraperWithCapabilityAnyEnabled_Theme_Movie(ByVal cap As Enums.ModifierType) As Boolean
        Dim ret As Boolean = False
        While Not ModulesLoaded
            Application.DoEvents()
        End While
        For Each _externalScraperModule As _externalScraperModuleClass_Theme_Movie In externalScrapersModules_Theme_Movie.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
            Try
                ret = True 'if a theme scraper is enabled we can exit.
                Exit For
            Catch ex As Exception
            End Try
        Next
        Return ret
    End Function

    Function ScraperWithCapabilityAnyEnabled_Theme_TV(ByVal cap As Enums.ModifierType) As Boolean
        Dim ret As Boolean = False
        While Not ModulesLoaded
            Application.DoEvents()
        End While
        For Each _externalScraperModule As _externalScraperModuleClass_Theme_TV In externalScrapersModules_Theme_TV.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
            Try
                ret = True 'if a theme scraper is enabled we can exit.
                Exit For
            Catch ex As Exception
            End Try
        Next
        Return ret
    End Function

    Function ScraperWithCapabilityAnyEnabled_Trailer_Movie(ByVal cap As Enums.ModifierType) As Boolean
        Dim ret As Boolean = False
        While Not ModulesLoaded
            Application.DoEvents()
        End While
        For Each _externalScraperModule As _externalScraperModuleClass_Trailer_Movie In externalScrapersModules_Trailer_Movie.Where(Function(e) e.ProcessorModule.ScraperEnabled).OrderBy(Function(e) e.ModuleOrder)
            Try
                ret = True 'if a trailer scraper is enabled we can exit.
                Exit For
            Catch ex As Exception
            End Try
        Next
        Return ret
    End Function

    ''' <summary>
    ''' Sets the enabled flag of the module identified by <paramref name="ModuleAssembly"/> to the value of <paramref name="value"/>
    ''' </summary>
    ''' <param name="ModuleAssembly"><c>String</c> representing the assembly name of the module</param>
    ''' <param name="value"><c>Boolean</c> value to set the enabled flag to</param>
    ''' <remarks></remarks>
    Public Sub SetModuleEnable_Generic(ByVal ModuleAssembly As String, ByVal value As Boolean)
        If (String.IsNullOrEmpty(ModuleAssembly)) Then
            logger.Error("[ModulesManager] [SetModuleEnable_Generic] Invalid ModuleAssembly")
            Return
        End If

        Dim modules As IEnumerable(Of _externalGenericModuleClass) = externalGenericModules.Where(Function(p) p.AssemblyName = ModuleAssembly)
        If (modules.Count < 0) Then
            logger.Warn("[ModulesManager] [SetModuleEnable_Generic] No modules of type <{0}> were found", ModuleAssembly)
        Else
            For Each _externalProcessorModule As _externalGenericModuleClass In modules
                Try
                    _externalProcessorModule.ProcessorModule.Enabled = value
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name & Convert.ToChar(Keys.Tab) & "Could not set module <" & ModuleAssembly & "> to enabled status <" & value & ">")
                End Try
            Next
        End If
    End Sub

    Public Sub SetScraperEnable_Data_Movie(ByVal ModuleAssembly As String, ByVal value As Boolean)
        If (String.IsNullOrEmpty(ModuleAssembly)) Then
            logger.Error("[ModulesManager] [SetScraperEnable_Data_Movie] Invalid ModuleAssembly")
            Return
        End If

        Dim modules As IEnumerable(Of _externalScraperModuleClass_Data_Movie) = externalScrapersModules_Data_Movie.Where(Function(p) p.AssemblyName = ModuleAssembly)
        If (modules.Count < 0) Then
            logger.Warn("[ModulesManager] [SetScraperEnable_Data_Movie]  modules of type <{0}> were found", ModuleAssembly)
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Data_Movie In modules
                Try
                    _externalScraperModule.ProcessorModule.ScraperEnabled = value
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name & Convert.ToChar(Keys.Tab) & "Could not set module <" & ModuleAssembly & "> to enabled status <" & value & ">")
                End Try
            Next
        End If
    End Sub

    Public Sub SetScraperEnable_Data_MovieSet(ByVal ModuleAssembly As String, ByVal value As Boolean)
        If (String.IsNullOrEmpty(ModuleAssembly)) Then
            logger.Error("[ModulesManager] [SetScraperEnable_Data_MovieSet] Invalid ModuleAssembly")
            Return
        End If

        Dim modules As IEnumerable(Of _externalScraperModuleClass_Data_MovieSet) = externalScrapersModules_Data_MovieSet.Where(Function(p) p.AssemblyName = ModuleAssembly)
        If (modules.Count < 0) Then
            logger.Warn("[ModulesManager] [SetScraperEnable_Data_MovieSet] No modules of type <{0}> were found", ModuleAssembly)
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Data_MovieSet In modules
                Try
                    _externalScraperModule.ProcessorModule.ScraperEnabled = value
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name & Convert.ToChar(Keys.Tab) & "Could not set module <" & ModuleAssembly & "> to enabled status <" & value & ">")
                End Try
            Next
        End If
    End Sub

    Public Sub SetScraperEnable_Data_TV(ByVal ModuleAssembly As String, ByVal value As Boolean)
        If (String.IsNullOrEmpty(ModuleAssembly)) Then
            logger.Error("[ModulesManager] [SetScraperEnable_Data_TV] Invalid ModuleAssembly")
            Return
        End If

        Dim modules As IEnumerable(Of _externalScraperModuleClass_Data_TV) = externalScrapersModules_Data_TV.Where(Function(p) p.AssemblyName = ModuleAssembly)
        If (modules.Count < 0) Then
            logger.Warn("[ModulesManager] [SetScraperEnable_Data_TV] No modules of type <{0}> were found", ModuleAssembly)
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Data_TV In modules
                Try
                    _externalScraperModule.ProcessorModule.ScraperEnabled = value
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name & Convert.ToChar(Keys.Tab) & "Could not set module <" & ModuleAssembly & "> to enabled status <" & value & ">")
                End Try
            Next
        End If
    End Sub

    Public Sub SetScraperEnable_Image_Movie(ByVal ModuleAssembly As String, ByVal value As Boolean)
        If (String.IsNullOrEmpty(ModuleAssembly)) Then
            logger.Error("[ModulesManager] [SetScraperEnable_Image_Movie] Invalid ModuleAssembly")
            Return
        End If

        Dim modules As IEnumerable(Of _externalScraperModuleClass_Image_Movie) = externalScrapersModules_Image_Movie.Where(Function(p) p.AssemblyName = ModuleAssembly)
        If (modules.Count < 0) Then
            logger.Warn("[ModulesManager] [SetScraperEnable_Image_Movie] No modules of type <{0}> were found", ModuleAssembly)
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Image_Movie In modules
                Try
                    _externalScraperModule.ProcessorModule.ScraperEnabled = value
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name & Convert.ToChar(Keys.Tab) & "Could not set module <" & ModuleAssembly & "> to enabled status <" & value & ">")
                End Try
            Next
        End If
    End Sub

    Public Sub SetScraperEnable_Image_MovieSet(ByVal ModuleAssembly As String, ByVal value As Boolean)
        If (String.IsNullOrEmpty(ModuleAssembly)) Then
            logger.Error("[ModulesManager] [SetScraperEnable_Image_MovieSet] Invalid ModuleAssembly")
            Return
        End If

        Dim modules As IEnumerable(Of _externalScraperModuleClass_Image_MovieSet) = externalScrapersModules_Image_MovieSet.Where(Function(p) p.AssemblyName = ModuleAssembly)
        If (modules.Count < 0) Then
            logger.Warn("[ModulesManager] [SetScraperEnable_Image_MovieSet] No modules of type <{0}> were found", ModuleAssembly)
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Image_MovieSet In modules
                Try
                    _externalScraperModule.ProcessorModule.ScraperEnabled = value
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name & Convert.ToChar(Keys.Tab) & "Could not set module <" & ModuleAssembly & "> to enabled status <" & value & ">")
                End Try
            Next
        End If
    End Sub

    Public Sub SetScraperEnable_Image_TV(ByVal ModuleAssembly As String, ByVal value As Boolean)
        If (String.IsNullOrEmpty(ModuleAssembly)) Then
            logger.Error("[ModulesManager] [SetScraperEnable_Image_TV] Invalid ModuleAssembly")
            Return
        End If

        Dim modules As IEnumerable(Of _externalScraperModuleClass_Image_TV) = externalScrapersModules_Image_TV.Where(Function(p) p.AssemblyName = ModuleAssembly)
        If (modules.Count < 0) Then
            logger.Warn("[ModulesManager] [SetScraperEnable_Image_TV] No modules of type <{0}> were found", ModuleAssembly)
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Image_TV In externalScrapersModules_Image_TV.Where(Function(p) p.AssemblyName = ModuleAssembly)
                Try
                    _externalScraperModule.ProcessorModule.ScraperEnabled = value
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name)
                End Try
            Next
        End If
    End Sub

    ''' <summary>
    ''' Sets the enabled flag of the module identified by <paramref name="ModuleAssembly"/> to the value of <paramref name="value"/>
    ''' </summary>
    ''' <param name="ModuleAssembly"><c>String</c> representing the assembly name of the module</param>
    ''' <param name="value"><c>Boolean</c> value to set the enabled flag to</param>
    ''' <remarks></remarks>

    Public Sub SetScraperEnable_Theme_Movie(ByVal ModuleAssembly As String, ByVal value As Boolean)
        If (String.IsNullOrEmpty(ModuleAssembly)) Then
            logger.Error("[ModulesManager] [SetScraperEnable_Theme_Movie] Invalid ModuleAssembly")
            Return
        End If

        Dim modules As IEnumerable(Of _externalScraperModuleClass_Theme_Movie) = externalScrapersModules_Theme_Movie.Where(Function(p) p.AssemblyName = ModuleAssembly)
        If (modules.Count < 0) Then
            logger.Warn("[ModulesManager] [SetScraperEnable_Theme_Movie] No modules of type <{0}> were found", ModuleAssembly)
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Theme_Movie In modules
                Try
                    _externalScraperModule.ProcessorModule.ScraperEnabled = value
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name & Convert.ToChar(Keys.Tab) & "Could not set module <" & ModuleAssembly & "> to enabled status <" & value & ">")
                End Try
            Next
        End If
    End Sub

    Public Sub SetScraperEnable_Theme_TV(ByVal ModuleAssembly As String, ByVal value As Boolean)
        If (String.IsNullOrEmpty(ModuleAssembly)) Then
            logger.Error("[ModulesManager] [SetScraperEnable_Theme_TV] Invalid ModuleAssembly")
            Return
        End If

        Dim modules As IEnumerable(Of _externalScraperModuleClass_Theme_TV) = externalScrapersModules_Theme_TV.Where(Function(p) p.AssemblyName = ModuleAssembly)
        If (modules.Count < 0) Then
            logger.Warn("[ModulesManager] [SetScraperEnable_Theme_TV] No modules of type <{0}> were found", ModuleAssembly)
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Theme_TV In modules
                Try
                    _externalScraperModule.ProcessorModule.ScraperEnabled = value
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name & Convert.ToChar(Keys.Tab) & "Could not set module <" & ModuleAssembly & "> to enabled status <" & value & ">")
                End Try
            Next
        End If
    End Sub
    ''' <summary>
    ''' Sets the enabled flag of the module identified by <paramref name="ModuleAssembly"/> to the value of <paramref name="value"/>
    ''' </summary>
    ''' <param name="ModuleAssembly"><c>String</c> representing the assembly name of the module</param>
    ''' <param name="value"><c>Boolean</c> value to set the enabled flag to</param>
    ''' <remarks></remarks>

    Public Sub SetScraperEnable_Trailer_Movie(ByVal ModuleAssembly As String, ByVal value As Boolean)
        If (String.IsNullOrEmpty(ModuleAssembly)) Then
            logger.Error("[ModulesManager] [SetScraperEnable_Trailer_Movie] Invalid ModuleAssembly")
            Return
        End If

        Dim modules As IEnumerable(Of _externalScraperModuleClass_Trailer_Movie) = externalScrapersModules_Trailer_Movie.Where(Function(p) p.AssemblyName = ModuleAssembly)
        If (modules.Count < 0) Then
            logger.Warn("[ModulesManager] [SetScraperEnable_Trailer_Movie] No modules of type <{0}> were found", ModuleAssembly)
        Else
            For Each _externalScraperModule As _externalScraperModuleClass_Trailer_Movie In modules
                Try
                    _externalScraperModule.ProcessorModule.ScraperEnabled = value
                Catch ex As Exception
                    logger.Error(ex, New StackFrame().GetMethod().Name & Convert.ToChar(Keys.Tab) & "Could not set module <" & ModuleAssembly & "> to enabled status <" & value & ">")
                End Try
            Next
        End If
    End Sub

    Private Sub GenericRunCallBack(ByVal mType As Enums.ModuleEventType, ByRef _params As List(Of Object))
        RaiseEvent GenericEvent(mType, _params)
    End Sub

#End Region 'Methods

#Region "Nested Types"

    Structure AssemblyListItem

#Region "Fields"

        Public Assembly As Reflection.Assembly
        Public AssemblyName As String
        Public AssemblyVersion As Version

#End Region 'Fields

    End Structure

    Structure VersionItem

#Region "Fields"

        Public AssemblyFileName As String
        Public Name As String
        Public NeedUpdate As Boolean
        Public Version As String

#End Region 'Fields

    End Structure

    Class EmberRuntimeObjects

#Region "Fields"

        Private _ListMovieSets As String
        Private _ListMovies As String
        Private _ListTVShows As String
        Private _LoadMedia As LoadMedia
        Private _OpenImageViewer As OpenImageViewer


#End Region 'Fields

#Region "Delegates"

        Delegate Sub LoadMedia(ByVal Scan As Structures.ScanOrClean, ByVal SourceID As Long)

        'all runtime object including Function (delegate) that need to be exposed to Modules
        Delegate Sub OpenImageViewer(ByVal _Image As Image)

#End Region 'Delegates

#Region "Properties"

        Public Property ListMovies() As String
            Get
                Return If(_ListMovies IsNot Nothing, _ListMovies, "movielist")
            End Get
            Set(ByVal value As String)
                _ListMovies = value
            End Set
        End Property

        Public Property ListMovieSets() As String
            Get
                Return If(_ListMovieSets IsNot Nothing, _ListMovieSets, "setslist")
            End Get
            Set(ByVal value As String)
                _ListMovieSets = value
            End Set
        End Property

        Public Property ListTVShows() As String
            Get
                Return If(_ListTVShows IsNot Nothing, _ListTVShows, "tvshowlist")
            End Get
            Set(ByVal value As String)
                _ListTVShows = value
            End Set
        End Property

        Public Property FilterMovies() As String = String.Empty

        Public Property FilterMoviesSearch() As String = String.Empty

        Public Property FilterMoviesType() As String = String.Empty

        Public Property FilterTVShows() As String = String.Empty

        Public Property FilterTVShowsSearch() As String = String.Empty

        Public Property FilterTVShowsType() As String = String.Empty

        Public Property MediaTabSelected() As Settings.MainTabSorting = New Settings.MainTabSorting

        Public Property MainToolStrip() As ToolStrip = New ToolStrip

        Public Property MediaListMovies() As DataGridView = New DataGridView

        Public Property MediaListMovieSets() As DataGridView = New DataGridView

        Public Property MediaListTVEpisodes() As DataGridView = New DataGridView

        Public Property MediaListTVSeasons() As DataGridView = New DataGridView

        Public Property MediaListTVShows() As DataGridView = New DataGridView

        Public Property ContextMenuMovieList() As ContextMenuStrip = New ContextMenuStrip

        Public Property ContextMenuMovieSetList() As ContextMenuStrip = New ContextMenuStrip

        Public Property ContextMenuTVEpisodeList() As ContextMenuStrip = New ContextMenuStrip

        Public Property ContextMenuTVSeasonList() As ContextMenuStrip = New ContextMenuStrip

        Public Property ContextMenuTVShowList() As ContextMenuStrip = New ContextMenuStrip

        Public Property MainMenu() As MenuStrip = New MenuStrip

        Public Property TrayMenu() As ContextMenuStrip = New ContextMenuStrip

        Public Property MainTabControl() As TabControl = New TabControl

#End Region 'Properties

#Region "Methods"

        Public Sub DelegateLoadMedia(ByRef lm As LoadMedia)
            'Setup from EmberAPP
            _LoadMedia = lm
        End Sub

        Public Sub DelegateOpenImageViewer(ByRef IV As OpenImageViewer)
            _OpenImageViewer = IV
        End Sub

        Public Sub InvokeLoadMedia(ByVal Scan As Structures.ScanOrClean, Optional ByVal SourceID As Long = -1)
            'Invoked from Modules
            _LoadMedia.Invoke(Scan, SourceID)
        End Sub

        Public Sub InvokeOpenImageViewer(ByRef _image As Image)
            _OpenImageViewer.Invoke(_image)
        End Sub

#End Region 'Methods

    End Class

    Class _externalGenericModuleClass

#Region "Fields"

        Public AssemblyFileName As String

        'Public Enabled As Boolean
        Public AssemblyName As String
        Public ModuleOrder As Integer 'TODO: not important at this point.. for 1.5
        Public ProcessorModule As Interfaces.GenericModule 'Object
        Public Type As List(Of Enums.ModuleEventType)
        Public ContentType As Enums.ContentType = Enums.ContentType.Generic

#End Region 'Fields

    End Class

    Class _externalScraperModuleClass_Data_Movie

#Region "Fields"

        Public AssemblyFileName As String
        Public AssemblyName As String
        Public ProcessorModule As Interfaces.ScraperModule_Data_Movie 'Object
        Public ModuleOrder As Integer
        Public ContentType As Enums.ContentType = Enums.ContentType.Movie

#End Region 'Fields

    End Class

    Class _externalScraperModuleClass_Data_MovieSet

#Region "Fields"

        Public AssemblyFileName As String
        Public AssemblyName As String
        Public ProcessorModule As Interfaces.ScraperModule_Data_MovieSet 'Object
        Public ModuleOrder As Integer
        Public ContentType As Enums.ContentType = Enums.ContentType.MovieSet

#End Region 'Fields

    End Class

    Class _externalScraperModuleClass_Data_TV

#Region "Fields"

        Public AssemblyFileName As String
        Public AssemblyName As String
        Public ProcessorModule As Interfaces.ScraperModule_Data_TV 'Object
        Public ModuleOrder As Integer
        Public ContentType As Enums.ContentType = Enums.ContentType.TV

#End Region 'Fields

    End Class

    Class _externalScraperModuleClass_Image_Movie

#Region "Fields"

        Public AssemblyFileName As String
        Public AssemblyName As String
        Public ProcessorModule As Interfaces.ScraperModule_Image_Movie  'Object
        Public ModuleOrder As Integer
        Public ContentType As Enums.ContentType = Enums.ContentType.Movie

#End Region 'Fields

    End Class

    Class _externalScraperModuleClass_Image_MovieSet

#Region "Fields"

        Public AssemblyFileName As String
        Public AssemblyName As String
        Public ProcessorModule As Interfaces.ScraperModule_Image_MovieSet  'Object
        Public ModuleOrder As Integer
        Public ContentType As Enums.ContentType = Enums.ContentType.MovieSet

#End Region 'Fields

    End Class

    Class _externalScraperModuleClass_Image_TV

#Region "Fields"

        Public AssemblyFileName As String
        Public AssemblyName As String
        Public ProcessorModule As Interfaces.ScraperModule_Image_TV  'Object
        Public ModuleOrder As Integer
        Public ContentType As Enums.ContentType = Enums.ContentType.TV

#End Region 'Fields

    End Class

    Class _externalScraperModuleClass_Theme_Movie

#Region "Fields"

        Public AssemblyFileName As String
        Public AssemblyName As String
        Public ProcessorModule As Interfaces.ScraperModule_Theme_Movie     'Object
        Public ModuleOrder As Integer
        Public ContentType As Enums.ContentType = Enums.ContentType.Movie

#End Region 'Fields

    End Class

    Class _externalScraperModuleClass_Theme_TV

#Region "Fields"

        Public AssemblyFileName As String
        Public AssemblyName As String
        Public ProcessorModule As Interfaces.ScraperModule_Theme_TV  'Object
        Public ModuleOrder As Integer
        Public ContentType As Enums.ContentType = Enums.ContentType.TV

#End Region 'Fields

    End Class

    Class _externalScraperModuleClass_Trailer_Movie

#Region "Fields"

        Public AssemblyFileName As String
        Public AssemblyName As String
        Public ProcessorModule As Interfaces.ScraperModule_Trailer_Movie     'Object
        Public ModuleOrder As Integer
        Public ContentType As Enums.ContentType = Enums.ContentType.Movie

#End Region 'Fields

    End Class

    <XmlRoot("EmberModule")> _
    Class _XMLEmberModuleClass

#Region "Fields"

        Public AssemblyFileName As String
        Public AssemblyName As String
        Public ContentType As Enums.ContentType
        Public GenericEnabled As Boolean
        Public PostScraperEnabled As Boolean    'only for TV
        Public PostScraperOrder As Integer      'only for TV
        Public ModuleEnabled As Boolean
        Public ModuleOrder As Integer

#End Region 'Fields

    End Class

#End Region 'Nested Types

    Protected Overrides Sub Finalize()
        MyBase.Finalize()
    End Sub
End Class
