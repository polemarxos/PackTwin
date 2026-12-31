Imports System.IO
Imports System.Text
Imports System.Text.RegularExpressions

''' <summary>
''' The comment at the very end of a ZIP. ZIP has no field for the compression level, so it is written there as one line of text;
''' other programs show it as a comment and ignore it. A comment that is already there is kept.
''' </summary>
Public Module ZipNote
    Private Const Mark As String = "PackTwin: compression level "
    Private ReadOnly Line As New Regex("(?:\r\n|\n)?PackTwin: compression level ([0-5]) of 5")

    ''' <summary>Where the end record starts, or -1 when this file has none.</summary>
    Private Function FindEnd(fs As FileStream, ByRef comment As Byte()) As Long
        Dim n = CInt(Math.Min(fs.Length, 65557)), b(Math.Max(0, n - 1)) As Byte
        If n < 22 Then Return -1
        fs.Position = fs.Length - n
        fs.ReadExactly(b, 0, n)
        For i = n - 22 To 0 Step -1
            If b(i) = &H50 AndAlso b(i + 1) = &H4B AndAlso b(i + 2) = 5 AndAlso b(i + 3) = 6 AndAlso b(i + 20) + 256 * b(i + 21) = n - i - 22 Then
                comment = b.Skip(i + 22).ToArray()
                Return fs.Length - n + i
            End If
        Next
        Return -1
    End Function

    Public Function Read(file As String) As Byte()
        Dim c As Byte() = {}
        Using fs As New FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
            FindEnd(fs, c)
        End Using
        Return c
    End Function

    ''' <summary>0-5, or -1 when nothing is written.</summary>
    Public Function Level(comment As Byte()) As Integer
        Dim m = Line.Match(Encoding.Latin1.GetString(comment))
        Return If(m.Success, Integer.Parse(m.Groups(1).Value), -1)
    End Function

    ''' <param name="comment">The comment to keep, byte for byte.</param>
    Public Sub Write(file As String, comment As Byte(), level As Integer)
        Dim text = Line.Replace(Encoding.Latin1.GetString(comment), "")
        If level >= 0 Then text &= If(text = "", "", vbCrLf) & Mark & level & " of 5"
        Dim b = Encoding.Latin1.GetBytes(text)
        If b.Length > 65535 Then b = comment
        Using fs As New FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            Dim old As Byte() = {}, at = FindEnd(fs, old)
            If at < 0 Then Return
            fs.SetLength(at + 22)
            fs.Position = at + 20
            fs.WriteByte(CByte(b.Length And 255)) : fs.WriteByte(CByte(b.Length >> 8))
            fs.Write(b, 0, b.Length)
        End Using
    End Sub
End Module
