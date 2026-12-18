Imports System.Runtime.Serialization

Namespace FanartTVs
    'Only the fields used by Ember's artwork projection are represented here.
    'The JSON names follow the public Fanart.tv v3 API contract (https://api.fanart.tv/).
    <DataContract>
    Friend NotInheritable Class CatalogImage
        <DataMember(Name:="url")>
        Public Property Url As String

        <DataMember(Name:="lang")>
        Public Property Lang As String

        <DataMember(Name:="likes")>
        Public Property Likes As String

        <DataMember(Name:="disc")>
        Public Property Disc As String

        <DataMember(Name:="disc_type")>
        Public Property DiscType As String

        <DataMember(Name:="season")>
        Public Property Season As String
    End Class

    <DataContract>
    Friend NotInheritable Class MovieArtworkCatalog
        <DataMember(Name:="tmdb_id")>
        Public Property TmdbId As String

        <DataMember(Name:="imdb_id")>
        Public Property ImdbId As String

        <DataMember(Name:="moviebanner")>
        Public Property MovieBanner As List(Of CatalogImage)

        <DataMember(Name:="hdmovieclearart")>
        Public Property HDMovieClearArt As List(Of CatalogImage)

        <DataMember(Name:="movieart")>
        Public Property MovieArt As List(Of CatalogImage)

        <DataMember(Name:="hdmovielogo")>
        Public Property HDMovieLogo As List(Of CatalogImage)

        <DataMember(Name:="movielogo")>
        Public Property MovieLogo As List(Of CatalogImage)

        <DataMember(Name:="moviedisc")>
        Public Property MovieDisc As List(Of CatalogImage)

        <DataMember(Name:="moviebackground")>
        Public Property MovieBackground As List(Of CatalogImage)

        <DataMember(Name:="moviethumb")>
        Public Property MovieThumb As List(Of CatalogImage)

        <DataMember(Name:="movieposter")>
        Public Property MoviePoster As List(Of CatalogImage)
    End Class

    <DataContract>
    Friend NotInheritable Class TVArtworkCatalog
        <DataMember(Name:="thetvdb_id")>
        Public Property TheTvdbId As String

        <DataMember(Name:="tvbanner")>
        Public Property TVBanner As List(Of CatalogImage)

        <DataMember(Name:="characterart")>
        Public Property CharacterArt As List(Of CatalogImage)

        <DataMember(Name:="hdclearart")>
        Public Property HDClearArt As List(Of CatalogImage)

        <DataMember(Name:="clearart")>
        Public Property ClearArt As List(Of CatalogImage)

        <DataMember(Name:="hdtvlogo")>
        Public Property HDTVLogo As List(Of CatalogImage)

        <DataMember(Name:="clearlogo")>
        Public Property ClearLogo As List(Of CatalogImage)

        <DataMember(Name:="showbackground")>
        Public Property ShowBackground As List(Of CatalogImage)

        <DataMember(Name:="tvthumb")>
        Public Property TVThumb As List(Of CatalogImage)

        <DataMember(Name:="tvposter")>
        Public Property TVPoster As List(Of CatalogImage)

        <DataMember(Name:="seasonbanner")>
        Public Property SeasonBanner As List(Of CatalogImage)

        <DataMember(Name:="seasonthumb")>
        Public Property SeasonThumb As List(Of CatalogImage)

        <DataMember(Name:="seasonposter")>
        Public Property SeasonPoster As List(Of CatalogImage)
    End Class
End Namespace
