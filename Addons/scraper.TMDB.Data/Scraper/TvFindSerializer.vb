Imports System.IO
Imports System.Text
Imports Newtonsoft.Json
Imports TMDbLib.Objects.Find
Imports TMDbLib.Objects.Search
Imports TMDbLib.Utilities.Serializer

Friend NotInheritable Class TvFindSerializer
    Implements ITMDbSerializer

    Private Class TvFindResult
        <JsonProperty("tv_results")>
        Public Property Shows As List(Of ShowMatch)
    End Class

    Private Class ShowMatch
        <JsonProperty("id")>
        Public Property Id As Integer
    End Class

    Public Function Deserialize(source As Stream, type As Type) As Object Implements ITMDbSerializer.Deserialize
        If type IsNot GetType(FindContainer) Then Return TMDbJsonSerializer.Instance.Deserialize(source, type)

        ' Both add-ons only consume the TV show IDs from /find.
        ' An unrelated episode media_type can make TMDbLib reject the full response.
        Using reader As New StreamReader(source, Encoding.UTF8, True, 1024, leaveOpen:=True),
              json As New JsonTextReader(reader)
            Dim result = New JsonSerializer().Deserialize(Of TvFindResult)(json)
            Return New FindContainer With {
                .TvResults = result?.Shows?.Select(Function(show) New SearchTv With {.Id = If(show?.Id, 0)}).ToList()
            }
        End Using
    End Function

    Public Sub Serialize(destination As Stream, value As Object, type As Type) Implements ITMDbSerializer.Serialize
        TMDbJsonSerializer.Instance.Serialize(destination, value, type)
    End Sub
End Class
