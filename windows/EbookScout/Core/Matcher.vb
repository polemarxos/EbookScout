Imports System.Collections.Generic
Imports System.Linq
Imports System.Text.RegularExpressions

''' <summary>A search result from Prowlarr.</summary>
Public Class Release
    Public Property Guid As String = ""
    Public Property IndexerId As Integer
    Public Property Indexer As String = ""
    Public Property Title As String = ""
    Public Property Size As Long
    Public Property Seeders As Integer
    Public Property Leechers As Integer
    Public Property AgeDays As Integer
    Public Property Protocol As String = "torrent"
    Public Property DownloadUrl As String = ""
    Public Property MagnetUrl As String = ""
    Public Property InfoUrl As String = ""
    ''' <summary>2 = surely this book, 1 = maybe, or a collection that may have it, 0 = something else.</summary>
    Public Property Match As Integer

    ''' <summary>It was found as an audiobook.</summary>
    Public Property Audio As Boolean

    ''' <summary>EPUB, PDF, MP3 … or "" when the name does not say.</summary>
    Public ReadOnly Property Format As String
        Get
            Return If(Audio, BookMatcher.AudioFormatOf(Title), BookMatcher.FormatOf(Title))
        End Get
    End Property

    ''' <summary>"el", "en", "other", or "" when there is no sign of it.</summary>
    Public Property Language As String
        Get
            Return If(_language, BookMatcher.LanguageOf(Title))
        End Get
        Set(value As String)
            _language = value
        End Set
    End Property
    Private _language As String

    ''' <summary>The name does not say the language. It follows from which title of the book it uses.</summary>
    Public Property LanguageGuessed As Boolean

    Public ReadOnly Property IsPack As Boolean
        Get
            Return BookMatcher.IsPack(Title)
        End Get
    End Property
End Class

''' <summary>Which release, and which file inside it, is the book that is looked for.</summary>
Public Module BookMatcher
    Private ReadOnly Formats As String() = {"EPUB", "AZW3", "MOBI", "PDF", "FB2", "CBZ", "CBR", "DJVU", "RTF", "TXT"}
    Private ReadOnly RePack As New Regex("\b(collection|collected|complete works|books|ebooks|bundle|pack|library|trilogy|omnibus|series|saga|anthology|bibliography|\d+ ?book|απαντα|συλλογη|βιβλια|τριλογια|sillogi|syllogi|vivlia)\b")
    Private ReadOnly ReAudio As New Regex("\b(audiobook|audiobooks|audio book|audio books|audible|m4b|mp3|flac|aac|unabridged|abridged|narrated|\d+ ?kbps|ηχητικο)\b")
    Private ReadOnly ReVideo As New Regex("\b(\d{3,4}p|x26[45]|h ?26[45]|hevc|xvid|bluray|blu ray|brrip|bdrip|webrip|web dl|hdtv|dvdrip|dvd|hdcam|s\d\de\d\d)\b|\b(flac|discography|repack|fitgirl|codex|nsw|ps[345]|xbox)\b")
    Private ReadOnly ReFilm As New Regex("\b(\d{3,4}p|x26[45]|h ?26[45]|hevc|xvid|bluray|blu ray|brrip|bdrip|webrip|web dl|hdtv|dvdrip|hdcam|s\d\de\d\d|discography|repack|fitgirl|codex|nsw|ps[345]|xbox)\b")
    Private ReadOnly ReSpoken As New Regex("\b(audiobook|audiobooks|audio book|audio books|audible|m4b|unabridged|abridged|narrated|read by|ηχητικο|ακουστικο)\b")
    Private ReadOnly Sounds As String() = {"M4B", "MP3", "M4A", "FLAC", "AAC", "OGG", "OPUS"}
    Private ReadOnly ReGreek As New Regex("\b(greek|gr|ell|ελληνικα|ελληνικο|ellinika|ellhnika)\b")
    Private ReadOnly ReEnglish As New Regex("\b(english|eng|en)\b")
    Private ReadOnly ReOther As New Regex("\b(french|francais|fre|german|deutsch|ger|spanish|espanol|castellano|spa|esp|italian|italiano|ita|portuguese|portugues|russian|rus|polish|polski|dutch|nederlands|nl|swedish|turkish|hungarian|romanian|chinese|japanese|bulgarian|czech)\b|[\u0400-\u04ff\u4e00-\u9fff\u3040-\u30ff]")
    ''' <summary>Words around a title that say nothing about which book it is.</summary>
    Private ReadOnly Noise As String() = ("epub mobi pdf fb2 cbz cbr djvu rtf txt lit ebook ebooks book novel by retail scan ocr illustrated edition ed revised updated anniversary 1st 2nd 3rd english eng en greek gr ell a the and or με του τησ των απο και libgen z lib zlib org kindle true converted fixed proper hq isbn unknown μυθιστορημα εκδοσεισ βιβλιο ελληνικα ελληνικο ellinika series part vol volume azw azw3 audiobook audiobooks audio audible unabridged abridged mp3 m4b m4a flac narrated read kbps 32kbps 64kbps 96kbps 128kbps ηχητικο ακουστικο").Split(" "c)
    Private ReadOnly AllNoise As HashSet(Of String) = Noise.Concat(Noise.Select(AddressOf TextTools.Sound)).ToHashSet()
    Private ReadOnly ReNumber As New Regex("^v?\d+(th)?$")

    Public Function FormatOf(title As String) As String
        Dim t = " " & TextTools.Normalize(title) & " "
        Return If(Formats.FirstOrDefault(Function(f) t.Contains(" " & f.ToLowerInvariant() & " ")), "")
    End Function

    Public Function LanguageOf(title As String) As String
        Dim t = TextTools.Normalize(title)
        If TextTools.HasGreek(title) OrElse ReGreek.IsMatch(t) Then Return "el"
        If ReOther.IsMatch(t) Then Return "other"
        Return If(ReEnglish.IsMatch(t), "en", "")
    End Function

    ''' <summary>A release that uses the Greek title is Greek, also in Latin letters. One that uses the foreign title is most likely not.</summary>
    Public Sub ReadLanguage(b As Book, r As Release)
        Dim said = LanguageOf(r.Title)
        r.Language = said : r.LanguageGuessed = False
        If said <> "" OrElse r.Match = 0 OrElse r.IsPack Then Return
        Dim greek = {b.Title, b.Original}.FirstOrDefault(Function(x) TextTools.HasGreek(x)), foreign = {b.Title, b.Original}.FirstOrDefault(Function(x) Not String.IsNullOrWhiteSpace(x) AndAlso Not TextTools.HasGreek(x))
        Dim bare = Function(t As String) New Book With {.Title = t, .Authors = b.Authors}
        If foreign IsNot Nothing AndAlso Score(bare(foreign), r.Title) > 0 Then
            If b.Id <> "" Then r.Language = "en" : r.LanguageGuessed = True
        ElseIf greek IsNot Nothing Then
            r.Language = "el" : r.LanguageGuessed = True
        End If
    End Sub

    Public Function IsPack(title As String) As Boolean
        Return RePack.IsMatch(TextTools.Normalize(title))
    End Function

    ''' <summary>Audiobooks, films and games. When all kinds were asked for, only what surely is a book stays.</summary>
    Public Function IsOther(title As String, size As Long, anyKind As Boolean) As Boolean
        Dim t = TextTools.Normalize(title)
        If ReAudio.IsMatch(t) OrElse ReVideo.IsMatch(t) Then Return FormatOf(title) = "" OrElse ReVideo.IsMatch(t)
        Return anyKind AndAlso FormatOf(title) = "" AndAlso Not Regex.IsMatch(t, "\be ?books?\b") AndAlso size > 300_000_000
    End Function

    Public Function AudioFormatOf(title As String) As String
        Dim t = " " & TextTools.Normalize(title) & " "
        Return If(Sounds.FirstOrDefault(Function(f) t.Contains(" " & f.ToLowerInvariant() & " ")), "")
    End Function

    ''' <summary>The same question for a search of audiobooks: films, games, and books to read that were put in the wrong place. Outside the place for audiobooks the name has to say that it is one.</summary>
    Public Function IsNotAudio(title As String, anyKind As Boolean) As Boolean
        Dim t = TextTools.Normalize(title), spoken = ReSpoken.IsMatch(t)
        Return ReFilm.IsMatch(t) OrElse (Not spoken AndAlso (anyKind OrElse (FormatOf(title) <> "" AndAlso AudioFormatOf(title) = "")))
    End Function

    ''' <summary>The title without what comes after a colon or in brackets, because releases seldom have that.</summary>
    Public Function Main(title As String) As String
        Dim t = Regex.Replace(If(title, ""), "\s*[\(\[].*?[\)\]]", " ").Trim()
        Dim i = t.IndexOfAny({":"c, ";"c})
        If i >= 3 Then t = t.Substring(0, i)
        Return If(TextTools.Normalize(t) = "", If(title, ""), t.Trim())
    End Function

    ''' <summary>The family name, also of "Kazantzakis, Nikos".</summary>
    Public Function Family(author As String) As String
        Dim a = If(author, "")
        If a.Contains(","c) Then a = a.Substring(0, a.IndexOf(","c))
        Dim w = TextTools.Normalize(a).Split(" "c, StringSplitOptions.RemoveEmptyEntries).Where(Function(x) x <> "jr" AndAlso x <> "sr" AndAlso x <> "iii" AndAlso x <> "ii").ToArray()
        Return If(w.Length = 0, "", w(w.Length - 1))
    End Function

    ''' <summary>The questions for the indexers, in order, until one brings a sure answer.</summary>
    Public Function Queries(b As Book, Optional greek As Boolean = False) As List(Of (Text As String, AnyKind As Boolean))
        Dim q As New List(Of (Text As String, AnyKind As Boolean))
        Dim family1 = Family(b.Author)
        ' The Greek title is not known, but many releases say their language.
        If greek AndAlso Not TextTools.HasGreek(b.Title) Then q.Add((Regex.Replace(Main(b.Title), "[^\p{L}\p{N}' ]+", " ").Trim() & " greek", False))
        For Each t In {b.Title, b.Original}.Where(Function(x) Not String.IsNullOrWhiteSpace(x)).Select(AddressOf Main).Distinct()
            Dim plain = Regex.Replace(t, "[^\p{L}\p{N}' ]+", " ").Trim()
            q.Add(((plain & " " & family1).Trim(), False))
            If TextTools.HasGreek(plain) Then q.Add((TextTools.ToLatin(plain & " " & family1).Trim(), False))
            If family1 <> "" Then q.Add((plain, False))
        Next
        If q.Count > 0 Then q.Add((q(If(q(0).Text.EndsWith(" greek", StringComparison.Ordinal) AndAlso q.Count > 1, 1, 0)).Text, True))
        Return q.Select(Function(x) (Regex.Replace(x.Text, "\s+", " "), x.AnyKind)).Where(Function(x) x.Item1 <> "").Distinct().ToList()
    End Function

    ''' <summary>
    ''' May a sure result end the search after this question, whatever its language? Who wants the book in Greek is not served by the
    ''' first English one: the questions with the Greek title are all asked.
    ''' </summary>
    Public Function Enough(b As Book, greek As Boolean, question As String) As Boolean
        If Not greek AndAlso Not TextTools.HasGreek(b.Title) Then Return True
        Dim foreign = If(b.Original = "", "", TextTools.Normalize(Main(b.Original)))
        If foreign <> "" Then Return TextTools.Normalize(question).StartsWith(foreign, StringComparison.Ordinal)
        Return Not TextTools.HasGreek(b.Title) AndAlso Not question.EndsWith(" greek", StringComparison.Ordinal)
    End Function

    ''' <summary>2 = surely this book, 1 = maybe, 0 = something else.</summary>
    Public Function Score(b As Book, name As String) As Integer
        Dim best = 0
        For Each t In {b.Title, b.Original}.Where(Function(x) Not String.IsNullOrWhiteSpace(x))
            best = Math.Max(best, ScoreOne(TextTools.Normalize(Main(t)), b, TextTools.Normalize(name), Function(x) TextTools.Normalize(x)))
            If best < 2 AndAlso (TextTools.HasGreek(t) OrElse TextTools.HasGreek(name)) Then
                best = Math.Max(best, ScoreOne(TextTools.Sound(Main(t)), b, TextTools.Sound(name), Function(x) TextTools.Sound(x)))
            End If
        Next
        If best = 0 AndAlso IsPack(name) AndAlso WroteIt(b, TextTools.Normalize(name), Function(x) TextTools.Normalize(x)) Then best = 1
        Return best
    End Function

    Private Function WroteIt(b As Book, name As String, form As Func(Of String, String)) As Boolean
        Return b.Authors.Any(Function(a) Family(a) <> "" AndAlso (" " & name & " ").Contains(" " & form(Family(a)) & " "))
    End Function

    Private Function ScoreOne(title As String, b As Book, name As String, form As Func(Of String, String)) As Integer
        If title = "" Then Return 0
        Dim n = name.Split(" "c), t = title.Split(" "c)
        Dim people = b.Authors.SelectMany(Function(a) form(a).Split(" "c)).Where(Function(x) x <> "").ToHashSet()
        Dim known = WroteIt(b, name, form), best = 0
        ' A number before the title belongs to a series: Example Saga 02 - The Title
        For at = 0 To n.Length - t.Length
            If Not n.Skip(at).Take(t.Length).SequenceEqual(t) Then Continue For
            Dim before = n.Take(at).ToArray(), after = n.Skip(at + t.Length).ToArray()
            Dim numbered = before.Length > 0 AndAlso Regex.IsMatch(before(before.Length - 1), "^\d{1,3}$")
            Dim strangeBefore = Not numbered AndAlso before.Any(Function(w) Not people.Contains(w) AndAlso Not IsNoise(w))
            ' The word right after decides: "Example Title Returns" is another book, "Example Title Author" is not.
            Dim strangeAfter = after.Length > 0 AndAlso Not people.Contains(after(0)) AndAlso (Not IsNoise(after(0)) OrElse (after(0) = "and" OrElse after(0) = "και" OrElse after(0) = "or" OrElse after(0) = "του" OrElse after(0) = "των" OrElse after(0) = "τησ"))
            Dim s = If(strangeBefore OrElse strangeAfter, If(known, 1, 0), If(known, 2, If(b.Authors.Count = 0, 2, 1)))
            If b.Authors.Count = 0 AndAlso s = 0 Then s = 1 ' only typed words: whoever typed them decides
            best = Math.Max(best, s)
        Next
        Return best
    End Function

    Private Function IsNoise(w As String) As Boolean
        Return w.Length = 1 OrElse AllNoise.Contains(w) OrElse ReNumber.IsMatch(w)
    End Function

    ''' <summary>Orders the results: the right book first, then language and format, then how many people offer it.</summary>
    Public Function Rank(r As Release, wish As BookWish) As Double
        Dim s = r.Match * 10000.0
        If r.IsPack Then s -= 1500
        If wish.Language <> "" Then
            s += If(r.Language = wish.Language, 900, If(r.Language = "", If(wish.Language = "en", 500, 100), 0))
        ElseIf r.Language = "other" Then
            s -= 300
        End If
        s += FormatPoints(r.Format, wish)
        If r.Seeders <= 0 Then s -= 1200 Else s += Math.Min(200, Math.Log2(1 + r.Seeders) * 20)
        Return s
    End Function

    Private Function FormatPoints(format As String, wish As BookWish) As Double
        If format <> "" AndAlso format = wish.Format Then Return 400
        Select Case format
            Case "EPUB" : Return 300
            Case "M4B", "MP3" : Return 250
            Case "PDF" : Return 200
            Case "" : Return 180
            Case "AZW3", "MOBI" : Return 150
            Case Else : Return 100
        End Select
    End Function

    ''' <summary>
    ''' The file inside a torrent that is the book. Nothing when that is not sure, and then the reader is asked.
    ''' A torrent with only one book (in one or more formats) needs no matching: the reader chose it by its name.
    ''' </summary>
    Public Function Choose(b As Book, files As List(Of BookFile), wish As BookWish) As BookFile
        Dim real = files.Where(Function(f) f.Format <> "TXT" OrElse f.Size > 60_000).ToList()
        If real.Count = 0 Then real = files
        Dim bare = Function(f As BookFile) TextTools.Normalize(f.Name.Substring(0, Math.Max(0, f.Name.LastIndexOf("."c))))
        Dim pickBest = Function(l As IEnumerable(Of BookFile)) l.OrderByDescending(Function(f) FormatPoints(f.Format, wish)).ThenByDescending(Function(f) If(wish.Language <> "" AndAlso LanguageOf(f.Name) = wish.Language, 1, 0)).ThenByDescending(Function(f) f.Size).FirstOrDefault()
        If real.Select(bare).Distinct().Count() = 1 Then Return pickBest(real)
        ' The author is often only in the name of the folder.
        Dim sure = real.Where(Function(f) Score(b, bare(f)) = 2 OrElse (Score(New Book With {.Title = b.Title, .Original = b.Original}, bare(f)) = 2 AndAlso WroteIt(b, TextTools.Normalize(f.Path), Function(x) TextTools.Normalize(x)))).ToList()
        If sure.Count = 0 Then Return Nothing
        Return pickBest(sure)
    End Function
End Module
