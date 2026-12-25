Imports System.IO
Imports System.Runtime.CompilerServices
Imports System.Text
Imports Xunit

''' <summary>
''' The Android app has the same rules in another language. Both apps work through the same list of books and names, and
''' windows/tests/data/same.txt holds the answers. EBOOKSCOUT_WRITE=1 writes them again after a rule changed on purpose.
''' </summary>
Public Class SameTests
    Private Shared Function Here(<CallerFilePath> Optional f As String = "") As String
        Return Path.Combine(Path.GetDirectoryName(f), "..", "data")
    End Function

    <Fact>
    Public Sub BothAppsAnswerTheSame()
        Dim lines = File.ReadAllLines(Path.Combine(Here(), "books.txt")).Where(Function(x) x <> "").ToArray()
        Dim books = lines.TakeWhile(Function(x) x <> "---").Select(Function(x) x.Split("|"c)).Select(Function(p) New Book With {.Id = p(0), .Title = p(1), .Original = p(2), .Authors = p(3).Split(";"c, StringSplitOptions.RemoveEmptyEntries).ToList()}).ToList()
        Dim names = lines.SkipWhile(Function(x) x <> "---").Skip(1).ToList()
        Dim o As New StringBuilder(), inv = Globalization.CultureInfo.InvariantCulture
        For Each n In names
            o.Append($"N|{n}|{TextTools.Normalize(n)}|{TextTools.ToLatin(n)}|{TextTools.Sound(n)}|{BookMatcher.FormatOf(n)}|{BookMatcher.LanguageOf(n)}|{BookMatcher.IsPack(n)}|{BookMatcher.IsOther(n, 1000, False)}|{BookMatcher.IsOther(n, 400000000, True)}|{BookMatcher.AudioFormatOf(n)}|{BookMatcher.IsNotAudio(n, False)}|{BookMatcher.IsNotAudio(n, True)}").Append(vbLf)
        Next
        For i = 0 To books.Count - 1
            Dim b = books(i)
            o.Append($"B|{i}|{b.Key()}|{b.Display()}|{String.Join(";", BookMatcher.Queries(b, True).Concat(BookMatcher.Queries(b)).Select(Function(q) q.Text & If(q.AnyKind, "+", "")))}").Append(vbLf)
            For j = 0 To names.Count - 1
                Dim r As New Release With {.Title = names(j), .Seeders = j * 7 Mod 40, .Match = BookMatcher.Score(b, names(j))}
                BookMatcher.ReadLanguage(b, r)
                If r.Match > 0 Then o.Append($"M|{i}|{j}|{r.Match}|{r.Language}|{r.LanguageGuessed}|{BookMatcher.Rank(r, New BookWish With {.Language = "el"}).ToString("0.000", inv)}|{BookMatcher.Rank(r, New BookWish With {.Format = "PDF"}).ToString("0.000", inv)}").Append(vbLf)
            Next
            Dim files = names.Select(Function(n, j) New BookFile With {.Index = j, .Path = "Books/" & n & If(j Mod 3 = 0, ".pdf", If(j Mod 3 = 1, ".epub", ".txt")), .Size = 1000L * (j + 1) * (j + 1)}).ToList()
            Dim f = BookMatcher.Choose(b, files, New BookWish With {.Language = "el"})
            o.Append($"C|{i}|{If(f Is Nothing, -1, f.Index)}").Append(vbLf)
        Next
        For Each w In {("", "trending", "el"), ("", "greek", ""), ("", "crime", "en"), ("", "fantasy", ""), ("νησί: των", "trending", ""), ("island (2)", "crime", "el")}
            Dim walk As New BookWalk(w.Item1, w.Item2, w.Item3)
            For part = 1 To 3
                o.Append("W|" & Uri.UnescapeDataString(walk.NextAddress())).Append(vbLf)
                walk.Take(New List(Of Book))
                If walk.Ended Then Exit For
            Next
        Next
        Dim name = Path.Combine(Here(), "same.txt")
        If Environment.GetEnvironmentVariable("EBOOKSCOUT_WRITE") = "1" Then File.WriteAllText(name, o.ToString())
        Assert.Equal(File.ReadAllText(name).Replace(vbCr, ""), o.ToString().Replace(vbCr, ""))
    End Sub

    <Fact>
    Public Sub LanguageOfTexts()
        For Each l In File.ReadAllLines(Path.Combine(Here(), "texts.txt")).Where(Function(x) x <> "")
            Dim p = l.Split("|"c)
            Assert.Equal(p(0), BookLanguage.OfText(String.Concat(Enumerable.Repeat(p(1) & " ", 8))))
        Next
    End Sub
End Class
