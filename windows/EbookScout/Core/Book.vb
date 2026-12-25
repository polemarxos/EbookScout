Imports System.Collections.Generic
Imports System.Globalization
Imports System.Text
Imports System.Text.RegularExpressions

''' <summary>A book as the catalogue knows it, or only the words that somebody typed.</summary>
Public Class Book
    ''' <summary>Key of the work in Open Library, like OL45804W. "" when it was typed.</summary>
    Public Property Id As String = ""
    Public Property Title As String = ""
    ''' <summary>The title of the original, when Title is a translation.</summary>
    Public Property Original As String = ""
    Public Property Authors As New List(Of String)
    Public Property Year As Integer
    Public Property Cover As Long
    Public Property Rating As Double
    ''' <summary>The catalogue says that there is a Greek edition. Its title is not always known.</summary>
    Public Property InGreek As Boolean

    Public ReadOnly Property Author As String
        Get
            Return If(Authors.Count = 0, "", Authors(0))
        End Get
    End Property

    Public Function Key() As String
        Return If(Id <> "", Id, "typed:" & TextTools.Normalize(Title & " " & Author))
    End Function

    Public Function Display() As String
        Return If(Author = "", Title, Author & " - " & Title)
    End Function
End Class

''' <summary>One file inside a torrent.</summary>
Public Class BookFile
    Public Property Index As Integer
    Public Property Path As String = ""
    Public Property Size As Long

    Public ReadOnly Property Name As String
        Get
            Return Path.Substring(Path.LastIndexOf("/"c) + 1)
        End Get
    End Property

    Public ReadOnly Property Format As String
        Get
            Dim i = Name.LastIndexOf("."c)
            Return If(i < 0, "", Name.Substring(i + 1).ToUpperInvariant())
        End Get
    End Property
End Class

''' <summary>What the reader likes best. Only an order: nothing is hidden because of it.</summary>
Public Class BookWish
    ''' <summary>"el", "en" or "" for any.</summary>
    Public Property Language As String = ""
    Public Property Format As String = "EPUB"
End Class

Public Module TextTools
    ''' <summary>Lower case, no accents, no punctuation. Apostrophes vanish, everything else becomes a space.</summary>
    Public Function Normalize(s As String) As String
        Dim sb As New StringBuilder()
        For Each c In If(s, "").Replace("&", " and ").Normalize(NormalizationForm.FormD)
            If CharUnicodeInfo.GetUnicodeCategory(c) = UnicodeCategory.NonSpacingMark Then Continue For
            If c = "'"c OrElse c = ChrW(&H2019) OrElse c = "`"c Then Continue For
            If Char.IsLetterOrDigit(c) Then
                Dim l = Char.ToLowerInvariant(c)
                sb.Append(If(l = "ς"c, "σ"c, l))
            Else
                sb.Append(" "c)
            End If
        Next
        Return String.Join(" ", sb.ToString().Split(New Char() {" "c}, StringSplitOptions.RemoveEmptyEntries))
    End Function

    Private Const GreekLetters As String = "αβγδεζηθικλμνξοπρστυφχψω"
    Private ReadOnly Latin As String() = {"a", "v", "g", "d", "e", "z", "i", "th", "i", "k", "l", "m", "n", "x", "o", "p", "r", "s", "t", "y", "f", "h", "ps", "o"}

    Public Function HasGreek(s As String) As Boolean
        Return Regex.IsMatch(If(s, ""), "[\u0370-\u03ff\u1f00-\u1fff]")
    End Function

    ''' <summary>Greek in Latin letters, as most people type it: Το νησί becomes to nisi.</summary>
    Public Function ToLatin(s As String) As String
        Dim sb As New StringBuilder(), t = Normalize(s).Replace("ου", "ou")
        For Each c In t
            Dim i = GreekLetters.IndexOf(c)
            If i < 0 Then sb.Append(c) Else sb.Append(Latin(i))
        Next
        Return sb.ToString()
    End Function

    ''' <summary>
    ''' How a word sounds. Greek is written with Latin letters in many ways (mithos, mythos, muthos), and all of them give the same here.
    ''' It is good only for comparing two texts of which at least one was Greek.
    ''' </summary>
    Public Function Sound(s As String) As String
        Dim t = Normalize(s)
        For Each p In {("μπ", "b"), ("ντ", "d"), ("γκ", "g"), ("γγ", "g"), ("αυ", "av"), ("ευ", "ev"), ("ου", "u"), ("ει", "i"), ("οι", "i"), ("υι", "i"), ("αι", "e")}
            t = t.Replace(p.Item1, p.Item2)
        Next
        t = ToLatin(t)
        For Each p In {("mp", "b"), ("nt", "d"), ("gk", "g"), ("gg", "g"), ("ph", "f"), ("kh", "h"), ("ch", "h"), ("ks", "x"), ("ou", "u"), ("ei", "i"), ("oi", "i"), ("ai", "e"), ("af", "av"), ("ef", "ev"), ("w", "o"), ("y", "i"), ("u", "i"), ("b", "v"), ("j", "z"), ("c", "k")}
            t = t.Replace(p.Item1, p.Item2)
        Next
        Return Regex.Replace(t, "([a-z])\1+", "$1")
    End Function

    Public Function FormatSize(bytes As Long) As String
        If bytes <= 0 Then Return "–"
        Dim v = CDbl(bytes)
        Dim units = {"B", "KB", "MB", "GB", "TB"}
        Dim i = 0
        While v >= 1024 AndAlso i < units.Length - 1
            v /= 1024 : i += 1
        End While
        Return v.ToString(If(i >= 3 OrElse (i = 2 AndAlso v < 10), "0.0", "0"), CultureInfo.InvariantCulture) & " " & units(i)
    End Function
End Module
