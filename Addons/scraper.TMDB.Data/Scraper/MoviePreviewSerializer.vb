Imports System.IO
Imports System.Text
Imports EmberAPI
Imports Newtonsoft.Json
Imports Newtonsoft.Json.Linq
Imports TMDbLib.Objects.Movies
Imports TMDbLib.Utilities.Serializer

Friend NotInheritable Class MoviePreviewSerializer
    Implements ITMDbSerializer

    Private ReadOnly _serializer As New TvFindSerializer()

    Public Function Deserialize(source As Stream, type As Type) As Object Implements ITMDbSerializer.Deserialize
        If type IsNot GetType(Movie) OrElse
            Not (Master.eSettings.MovieScraperMergePreview OrElse Master.eSettings.MovieScraperApplyVerifiedMerge) Then Return _serializer.Deserialize(source, type)

        Using reader As New StreamReader(source, Encoding.UTF8, True, 1024, leaveOpen:=True),
              json As New JsonTextReader(reader)
            Dim payload = JToken.Load(json)
            Dim translations = TryCast(payload.SelectToken("translations.translations"), JArray)
            If translations IsNot Nothing Then
                ' SDK movie translations share the TV model, which binds the "name" field.
                For Each entry In translations.OfType(Of JObject)()
                    Dim data = TryCast(entry("data"), JObject)
                    If data?("title")?.Type = JTokenType.String Then data("name") = data("title").DeepClone()
                Next
            End If
            Using normalized As New MemoryStream(Encoding.UTF8.GetBytes(payload.ToString(Formatting.None)))
                Return _serializer.Deserialize(normalized, type)
            End Using
        End Using
    End Function

    Public Sub Serialize(destination As Stream, value As Object, type As Type) Implements ITMDbSerializer.Serialize
        _serializer.Serialize(destination, value, type)
    End Sub
End Class
