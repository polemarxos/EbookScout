Imports System.Collections.Generic
Imports System.IO
Imports System.IO.Compression
Imports System.Linq
Imports System.Text
Imports System.Text.RegularExpressions

''' <summary>In which language a finished book really is, from what is written in it and not from its name.</summary>
Public Module BookLanguage
    ''' <summary>"el", "en", "other", or "?" when it can't be told (a scanned PDF, a comic).</summary>
    Public Function OfFile(name As String) As String
        Try
            Select Case Path.GetExtension(name).ToLowerInvariant()
                Case ".epub" : Return OfEpub(name)
                Case ".txt", ".fb2", ".rtf" : Return OfText(ReadStart(name, 400_000))
                Case ".mobi", ".azw", ".azw3" : Return OfMobi(name)
                Case ".pdf" : Return OfPdf(name)
            End Select
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is InvalidDataException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is ArgumentException OrElse TypeOf ex Is NotSupportedException
        End Try
        Return "?"
    End Function

    Private Function ReadStart(name As String, most As Integer) As String
        Using f = File.OpenRead(name)
            Return Decode(f, most)
        End Using
    End Function

    Private Function Decode(s As Stream, most As Integer) As String
        Dim b(most - 1) As Byte, n = s.ReadAtLeast(b, most, False)
        Using r As New StreamReader(New MemoryStream(b, 0, n), Encoding.UTF8, True)
            Return r.ReadToEnd()
        End Using
    End Function

    Private Function OfEpub(name As String) As String
        Using z = ZipFile.OpenRead(name)
            Dim text As New StringBuilder()
            ' The biggest chapters. Title pages and notes of publishers are small and often in another language.
            For Each e In z.Entries.Where(Function(x) Regex.IsMatch(x.Name, "\.x?html?$", RegexOptions.IgnoreCase)).OrderByDescending(Function(x) x.Length).Take(3)
                Using s = e.Open()
                    text.Append(" "c).Append(Decode(s, 200_000))
                End Using
            Next
            Return OfText(text.ToString())
        End Using
    End Function

    Public Function OfText(text As String) As String
        Dim t = Regex.Replace(text, "<(style|script)\b.*?</\1>|<[^>]*>|&#?\w+;", " ", RegexOptions.IgnoreCase Or RegexOptions.Singleline)
        Dim greek = 0, latin = 0, others = 0
        For Each c In t
            If Not Char.IsLetter(c) Then Continue For
            If (c >= ChrW(&H370) AndAlso c <= ChrW(&H3FF)) OrElse (c >= ChrW(&H1F00) AndAlso c <= ChrW(&H1FFF)) Then
                greek += 1
            ElseIf c < ChrW(&H250) Then
                latin += 1
            Else
                others += 1
            End If
        Next
        Dim all = greek + latin + others
        If all < 200 Then Return "?"
        If greek * 10 > all * 4 Then Return "el"
        If others * 2 > all Then Return "other"
        ' In English text about one word in ten is one of these, in other languages almost none.
        Dim words = Regex.Matches(t, "\p{L}+").Count, english = Regex.Matches(t, "\b(the|and|of|was|that|with|his|her)\b", RegexOptions.IgnoreCase).Count
        Return If(english * 100 > words * 5, "en", "other")
    End Function

    ' The number of the language that Windows uses is in the first record: 8 is Greek, 9 is English.
    Private Function OfMobi(name As String) As String
        Using f = File.OpenRead(name)
            Dim b(3) As Byte
            Dim number = Function(at As Long) As Long
                             f.Position = at
                             If f.ReadAtLeast(b, 4, False) < 4 Then Return 0
                             Return (CLng(b(0)) << 24) Or (CLng(b(1)) << 16) Or (CLng(b(2)) << 8) Or b(3)
                         End Function
            Dim code = number(number(78) + &H5C) And 255
            Return If(code = 8, "el", If(code = 9, "en", If(code = 0, "?", "other")))
        End Using
    End Function

    Private Function OfPdf(name As String) As String
        Using f = File.OpenRead(name)
            Dim b(CInt(Math.Min(f.Length, 30_000_000)) - 1) As Byte
            f.ReadAtLeast(b, b.Length, False)
            Dim m = Regex.Match(Encoding.Latin1.GetString(b), "/Lang\s*\(\s*([A-Za-z]{2})")
            If Not m.Success Then Return "?"
            Dim code = m.Groups(1).Value.ToLowerInvariant()
            Return If(code = "el" OrElse code = "en", code, "other")
        End Using
    End Function
End Module
