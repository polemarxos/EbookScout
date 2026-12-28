Imports System.Text.Json

''' <summary>Everything the app remembers. It lives in "data" next to the exe, so the whole folder is portable.</summary>
Public Class Settings
    Public Property Language As String = ""
    ''' <summary>Books in this language come first: "el", "en" or "" for any.</summary>
    Public Property BookLanguage As String = ""
    Public Property BookFormat As String = "EPUB"
    Public Property Shelf As String = "trending"
    Public Property BookFolder As String = ""
    Public Property Downloads As New List(Of DownloadItem)
    ''' <summary>Another Prowlarr instead of the own one. EbookScout then only asks it, and never starts, stops or changes it.</summary>
    Public Property OtherUrl As String = ""
    Public Property OtherKey As String = ""
    ''' <summary>The sign-in of the own Prowlarr.</summary>
    Public Property SrvUser As String = ""
    Public Property SrvPass As String = ""
    Public Property ProxySet As Boolean
    Public Property Net As NetMode = NetMode.Direct
    Public Property NetCard As String = ""
    Public Property WireGuard As String = ""
    Public Property NetToken As String = ""
    Public Property NetProxyPort As Integer
    ''' <summary>-1 = Prowlarr goes the same way as the app.</summary>
    Public Property SrvNet As Integer = -1
    Public Property SrvCard As String = ""
    Public Property SrvWireGuard As String = ""
    ''' <summary>This computer answers a phone that looks for it. Nothing = not decided yet. Before a phone was allowed it learns only the name of the computer.</summary>
    Public Property FindMe As Boolean?
    Public Property FirewallAsked As Boolean
    ''' <summary>Phones of the home may reach Prowlarr. Off until a phone was allowed or "Connect phone" was pressed.</summary>
    Public Property PhonesOn As Boolean
    Public Property PhonePort As Integer
    Public Property PhoneKey As String = ""
    Public Property NoticeSeen As Boolean
    ''' <summary>The person agreed to the text about lawful use.</summary>
    Public Property Agreed As Boolean
    Public Property AutoUpdate As Boolean = True
    Public Property DebugLog As Boolean = True

    Private Shared ReadOnly Opt As New JsonSerializerOptions With {.WriteIndented = True}

    Public Function Wish() As BookWish
        Return New BookWish With {.Language = BookLanguage, .Format = BookFormat}
    End Function

    Public Function Folder() As String
        If BookFolder <> "" Then Return BookFolder
        Dim d = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments)
        Return Path.Combine(If(d = "", AppContext.BaseDirectory, d), "EbookScout")
    End Function

    Public Shared ReadOnly Property DataDir As String
        Get
            Return Path.Combine(AppContext.BaseDirectory, "data")
        End Get
    End Property

    Private Shared ReadOnly Property FilePath As String
        Get
            Return Path.Combine(DataDir, "ebookscout.json")
        End Get
    End Property

    Public Shared Function Load() As Settings
        For Each f In {FilePath, FilePath & ".bak"}
            Try
                If File.Exists(f) Then Return If(JsonSerializer.Deserialize(Of Settings)(File.ReadAllText(f), Opt), New Settings())
            Catch ex As Exception When TypeOf ex Is JsonException OrElse TypeOf ex Is IOException
            End Try
        Next
        Return New Settings()
    End Function

    Public Sub Save()
        Directory.CreateDirectory(DataDir)
        Dim tmp = FilePath & ".tmp"
        File.WriteAllText(tmp, JsonSerializer.Serialize(Me, Opt))
        If File.Exists(FilePath) Then File.Replace(tmp, FilePath, FilePath & ".bak") Else File.Move(tmp, FilePath)
    End Sub
End Class
