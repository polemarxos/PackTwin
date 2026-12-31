Imports System.Globalization

''' <summary>Reads the text of "Rar.exe lt" (English output only, see RarTool.Lister).</summary>
Public Module RarListing
    Public Function Parse(text As String) As ArchiveInfo
        Dim info As New ArchiveInfo With {.Exists = True, .Kind = ArchiveKind.Rar}
        Dim byName As New Dictionary(Of String, Entry)(StringComparer.Ordinal)
        Dim order As New List(Of Entry)
        Dim cur As Entry = Nothing, kind = "", name = ""
        Dim finish = Sub()
                         If cur IsNot Nothing AndAlso kind <> "Service" AndAlso kind <> "" Then
                             cur.Rel = name.Replace("/"c, "\"c).TrimEnd("\"c)
                             cur.IsDir = kind = "Directory"
                             cur.IsSpecial = Not (kind = "File" OrElse kind = "Directory" OrElse kind = "File reference" OrElse kind = "Hard link")
                             ' A file split over several parts is listed once per part; the last one has the real checksum.
                             Dim old As Entry = Nothing
                             If byName.TryGetValue(cur.Rel, old) Then
                                 order(order.IndexOf(old)) = cur
                             Else
                                 order.Add(cur)
                             End If
                             byName(cur.Rel) = cur
                         End If
                         cur = Nothing : kind = "" : name = ""
                     End Sub
        For Each raw In text.Split(ControlChars.Lf)
            Dim line = raw.TrimEnd(ControlChars.Cr)
            Dim i = line.IndexOf(": ", StringComparison.Ordinal)
            If i < 0 Then Continue For
            Dim key = line.Substring(0, i).Trim(), value = line.Substring(i + 2)
            If key = "Name" AndAlso line.StartsWith("        Name: ", StringComparison.Ordinal) Then
                finish()
                cur = New Entry() : name = value
                Continue For
            End If
            If cur Is Nothing Then
                If key = "Details" Then
                    info.IsRar = value.StartsWith("RAR", StringComparison.Ordinal)
                    Dim parts = value.Split(","c).Select(Function(p) p.Trim()).ToList()
                    If parts.Any(Function(p) p.StartsWith("volume", StringComparison.Ordinal)) Then info.IsVolume = True
                    If parts.Contains("recovery record") Then info.HasRecovery = True
                    If parts.Contains("solid") Then info.IsSolid = True
                    If parts.Contains("lock") Then info.IsLocked = True
                    If parts.Contains("encrypted headers") Then info.HeadersEncrypted = True
                End If
                Continue For
            End If
            Select Case key
                Case "Archive" : finish()
                Case "Service" : finish()
                Case "Type" : kind = value.Trim()
                Case "Target" : cur.Target = value.Replace("/"c, "\"c)
                Case "Size" : Long.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, cur.Size)
                Case "mtime", "Modified" : SetTime(cur, value.Trim())
                Case "CRC32"
                    Dim c As UInteger
                    If UInteger.TryParse(value.Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, c) Then cur.Crc = c
                Case "Compression"
                    Dim m = System.Text.RegularExpressions.Regex.Match(value, "-m([0-5])")
                    If m.Success Then cur.Level = Integer.Parse(m.Groups(1).Value)
                    m = System.Text.RegularExpressions.Regex.Match(value, "-md=([\d.]+)([kmg])")
                    If m.Success Then cur.DictBytes = CLng(Double.Parse(m.Groups(1).Value, CultureInfo.InvariantCulture) * If(m.Groups(2).Value = "k", 1024L, If(m.Groups(2).Value = "m", 1024L * 1024, 1024L * 1024 * 1024)))
                Case "Flags" : If value.Contains("encrypted") Then cur.Encrypted = True : info.AnyEncrypted = True
            End Select
        Next
        finish()
        If info.HeadersEncrypted Then info.AnyEncrypted = True
        For Each e In order
            If e.Target <> "" AndAlso Not e.IsSpecial Then
                Dim src As Entry = Nothing
                e.Crc = Nothing
                If byName.TryGetValue(e.Target, src) Then
                    e.Crc = src.Crc
                    If e.Size = 0 Then e.Size = src.Size
                End If
            End If
        Next
        info.Entries = order
        Return info
    End Function

    Friend Sub SetTime(e As Entry, local As String)
        e.TimeUtc = ParseTime(local)
        e.OtherTimeUtc = e.TimeUtc
        If e.TimeUtc > Date.MinValue AndAlso TimeZoneInfo.Local.IsAmbiguousTime(e.TimeUtc.ToLocalTime()) Then e.OtherTimeUtc = e.TimeUtc.AddHours(-1)
    End Sub

    ''' <summary>"2024-07-01 12:00:01,123456700" in local time.</summary>
    Friend Function ParseTime(s As String) As Date
        Dim main = s, ticks = 0L
        Dim k = s.IndexOfAny({","c, "."c})
        If k > 0 Then
            main = s.Substring(0, k)
            Dim frac = s.Substring(k + 1).PadRight(7, "0"c).Substring(0, 7)
            Long.TryParse(frac, NumberStyles.None, CultureInfo.InvariantCulture, ticks)
        End If
        Dim d As Date
        For Each f In {"yyyy-MM-dd HH:mm:ss", "yyyy-MM-dd HH:mm"}
            If Date.TryParseExact(main, f, CultureInfo.InvariantCulture, DateTimeStyles.None, d) Then
                Return Date.SpecifyKind(d.AddTicks(ticks), DateTimeKind.Local).ToUniversalTime()
            End If
        Next
        Return Date.MinValue
    End Function
End Module
