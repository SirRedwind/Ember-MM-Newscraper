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
Imports System.Xml.Serialization

Public Class clsXmlTranslations

#Region "Fields"

    Shared _Logger As Logger = LogManager.GetCurrentClassLogger()

    Private Const DefaultLanguage As String = "en-US"
    Private Const NumbersLanguage As String = "db-DB"

#End Region 'Fields

#Region "Properties"

    Public ReadOnly Property Translations As List(Of TranslationProperty) = New List(Of TranslationProperty)

    ''' <summary>
    ''' The names of the files that do not contain texts in the current format
    ''' </summary>
    Public ReadOnly Property UnreadableFiles As List(Of String) = New List(Of String)

#End Region 'Properties

#Region "Constructors"

    Public Sub New()
        Me.New(Path.Combine(Path.GetDirectoryName(GetType(clsXmlTranslations).Assembly.Location), "Translations"))
    End Sub

    Friend Sub New(ByVal folder As String)
        If Directory.Exists(folder) Then
            For Each file In Directory.GetFiles(folder, "*.xml")
                'shows the number of each text, only useful for developers
                If Path.GetFileNameWithoutExtension(file).Equals(NumbersLanguage, StringComparison.OrdinalIgnoreCase) Then Continue For
                Dim translation = New TranslationProperty(New FileInfo(file))
                If translation.Strings.Count > 0 Then
                    Translations.Add(translation)
                Else
                    UnreadableFiles.Add(Path.GetFileName(file))
                End If
            Next
        End If
        'the English texts are also part of the program
        If Not Translations.Any(Function(f) f.Language = DefaultLanguage) Then Translations.Insert(0, New TranslationProperty(DefaultLanguage))
    End Sub

#End Region 'Constructors

#Region "Methods"

    Public Function Abort() As String
        Return Master.eLang.GetString(1171, "Abort")
    End Function


    Public Function All() As String
        Return String.Format("[{0}]", Master.eLang.GetString(569, "All"))
    End Function

    Public Function Apply() As String
        Return Master.eLang.GetString(276, "Apply")
    End Function

    Public Function Cancel() As String
        Return Master.eLang.GetString(167, "Cancel")
    End Function

    Public Function Close() As String
        Return Master.eLang.GetString(19, "Close")
    End Function

    Public Function Disabled() As String
        Return Master.eLang.GetString(571, "[Disabled]")
    End Function

    Public Function None() As String
        Return Master.eLang.GetString(570, "[none]")
    End Function

    Public Function OK() As String
        Return Master.eLang.GetString(179, "OK")
    End Function

    Public Function Skip() As String
        Return Master.eLang.GetString(1228, "Skip")
    End Function

    Public Function GetString(ByVal id As UInteger, ByVal defaultValue As String) As String
        Dim translation = Translations.FirstOrDefault(Function(f) f.Language = Master.eSettings.GeneralLanguage)
        If translation IsNot Nothing Then
            Dim str = translation.Strings.FirstOrDefault(Function(f) f.Id = id)
            If str IsNot Nothing Then Return str.Value
        End If
        Return defaultValue
    End Function

    Public Function GetString(ByVal id As Integer, ByVal defaultValue As String) As String
        If id < 0 Then Return defaultValue
        Return GetString(CUInt(id), defaultValue)
    End Function

#End Region 'Methods

#Region "Nested Types"

    <Serializable()>
    <XmlRoot("resources")>
    Public Class TranslationProperty

#Region "Properties"

        <XmlIgnore()>
        Public Property Description As String = String.Empty

        <XmlIgnore()>
        Public Property Language As String = String.Empty

        <XmlElement("string")>
        Public Property Strings As List(Of TranslationItemProperty) = New List(Of TranslationItemProperty)

#End Region 'Properties

#Region "Constructors"
        ''' <summary>
        ''' Needed for Load Sub
        ''' </summary>
        Private Sub New()
            Return
        End Sub

        Public Sub New(ByVal file As FileInfo)
            If Not file.Exists Then Return
            SetLanguage(Path.GetFileNameWithoutExtension(file.Name))
            Try
                Using objStreamReader = New StreamReader(file.FullName)
                    Strings = CType(New XmlSerializer(GetType(TranslationProperty)).Deserialize(objStreamReader), TranslationProperty).Strings
                End Using
            Catch ex As Exception
                _Logger.Warn("The language file ""{0}"" could not be read: {1}", file.Name, ex.GetBaseException.Message)
            End Try
        End Sub

        Friend Sub New(ByVal language As String)
            SetLanguage(language)
        End Sub

        Private Sub SetLanguage(ByVal name As String)
            Language = name
            Dim language_shortName As String = Nothing
            Dim country_shortName As String = Nothing
            If name.Length = 5 Then
                language_shortName = Localization.Languages.Get_Name_By_Alpha2(name.Substring(0, 2))
                country_shortName = Localization.Countries.Get_Name_By_Alpha2(name.Substring(3, 2))
            End If
            If language_shortName IsNot Nothing AndAlso country_shortName IsNot Nothing Then
                Description = String.Format("{0} ({1}) ({2})", language_shortName, country_shortName, name)
            Else
                Description = String.Format("{0} ({1})", "Unknown", name)
            End If
        End Sub

#End Region 'Constructors

    End Class

    <Serializable()>
    Public Class TranslationItemProperty

#Region "Properties"

        <XmlAttribute("name")>
        Public Property Id As UInteger = 0

        <XmlText()>
        Public Property Value As String = String.Empty

#End Region 'Properties

    End Class

#End Region 'Nested Types

End Class
