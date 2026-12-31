Imports System.Globalization
Imports System.IO
Imports System.Text
Imports System.Threading

''' <summary>ZIP and 7z files, through 7-Zip's 7z.exe. Its output is always in English.</summary>
Public Class SevenTool
    Inherits ArchiveTool

    Public ReadOnly Property Exe As String
    Private Shared ReadOnly Utf8 As New UTF8Encoding(False)

    Public Sub New(exe As String)
        Me.Exe = exe
    End Sub

    ''' <summary>7-Zip takes a password reliably only from its command line.</summary>
    Private Function Run(workDir As String, args As IEnumerable(Of String), password As String, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        If password.Contains(""""c) Then Throw New SyncException(T("Το 7-Zip δεν δέχεται κωδικό με διπλά εισαγωγικά ("").", "7-Zip can't take a password with double quotes ("")."))
        Dim all = args.ToList()
        all.InsertRange(1, {"-sccUTF-8", "-scsUTF-8", "-spd", "-bsp1"})
        If password <> "" Then all.Insert(1, "-p" & password)
        Dim r = Launch(Exe, workDir, all, "", Utf8, ct, onPercent)
        r.BadPassword = r.Code <> 0 AndAlso (r.Output.Contains("Wrong password") OrElse r.Output.Contains("Enter password"))
        r.Failed = r.Code > 1
        Return r
    End Function

    Public Overrides Function List(archive As String, password As String, ct As CancellationToken) As ArchiveInfo
        Dim r = Run(Path.GetDirectoryName(archive), {"l", "-slt", "--", archive}, password, ct, Nothing)
        If r.BadPassword Then Throw New PasswordNeededException(password <> "")
        If r.Failed Then Throw New SyncException(T("Το 7-Zip δεν μπόρεσε να διαβάσει το ¤", "7-Zip could not read the ¤") & Explain(r))
        Dim info = Parse(r.Output)
        info.FilePath = archive
        info.Stamp = StampOf(archive)
        If info.Kind = ArchiveKind.Zip Then info.SavedLevel = ZipNote.Level(ZipNote.Read(archive))
        If info.Kind = ArchiveKind.SevenZip AndAlso info.AnyEncrypted Then
            ' The names are hidden when the list can't be read without the password.
            info.HeadersEncrypted = password <> "" AndAlso Run(Path.GetDirectoryName(archive), {"l", "--", archive}, "", ct, Nothing).BadPassword
        End If
        Return info
    End Function

    Public Shared Function Parse(text As String) As ArchiveInfo
        Dim info As New ArchiveInfo With {.Exists = True, .Kind = ArchiveKind.Zip}
        Dim lines = text.Split(ControlChars.Lf).Select(Function(l) l.TrimEnd(ControlChars.Cr)).ToArray()
        Dim body = Array.FindIndex(lines, Function(l) l.StartsWith("----------", StringComparison.Ordinal))
        For i = 0 To If(body < 0, lines.Length, body) - 1
            If lines(i).StartsWith("Comment = ", StringComparison.Ordinal) Then Exit For
            If lines(i) = "Type = 7z" Then info.Kind = ArchiveKind.SevenZip
            If lines(i) = "Type = Split" OrElse lines(i) = "Multivolume = +" OrElse (lines(i).StartsWith("Volumes = ", StringComparison.Ordinal) AndAlso lines(i) <> "Volumes = 1") Then info.IsVolume = True
            If lines(i) = "Solid = +" Then info.IsSolid = True
        Next
        If body < 0 Then Return info
        Dim cur As Entry = Nothing
        For i = body + 1 To lines.Length - 1
            Dim k = lines(i).IndexOf(" = ", StringComparison.Ordinal)
            If k < 0 Then Continue For
            Dim key = lines(i).Substring(0, k), value = lines(i).Substring(k + 3)
            ' A new file starts after an empty line; a comment could also contain "Path = ".
            If key = "Path" AndAlso (i = body + 1 OrElse lines(i - 1) = "") Then
                cur = New Entry With {.Rel = value.Replace("/"c, "\"c).TrimEnd("\"c)}
                info.Entries.Add(cur)
                Continue For
            End If
            If cur Is Nothing Then Continue For
            Select Case key
                Case "Folder" : If value = "+" Then cur.IsDir = True
                Case "Size" : Long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, cur.Size)
                Case "Modified" : SetTime(cur, value)
                Case "Attributes"
                    If value.StartsWith("D", StringComparison.Ordinal) Then cur.IsDir = True
                    If System.Text.RegularExpressions.Regex.IsMatch(value, " l[r-][w-]") OrElse value.Split(" "c)(0).Contains("L"c) Then cur.IsSpecial = True
                Case "Symbolic Link", "Hard Link" : If value <> "" Then cur.IsSpecial = True
                Case "CRC"
                    Dim c As UInteger
                    If UInteger.TryParse(value, NumberStyles.HexNumber, CultureInfo.InvariantCulture, c) Then cur.Crc = c
                Case "Encrypted" : If value = "+" Then cur.Encrypted = True : info.AnyEncrypted = True
                Case "Block" : Integer.TryParse(value, cur.Block)
                Case "Method" : ReadMethod(cur, value, info)
            End Select
        Next
        For Each e In info.Entries
            If Not e.IsDir AndAlso e.Size = 0 AndAlso Not e.Crc.HasValue Then e.Crc = 0UI ' empty files have no checksum in 7z
        Next
        Return info
    End Function

    ''' <summary>
    ''' 7-Zip shows every date with today's distance from UTC, so in winter a summer file looks an hour early.
    ''' A plain ZIP date (no fraction) has no time zone at all: there the clock time as written is accepted too.
    ''' </summary>
    Private Shared Sub SetTime(e As Entry, value As String)
        If value = "" Then Return
        RarListing.SetTime(e, value)
        If e.TimeUtc = Date.MinValue Then Return
        Dim asWritten = e.TimeUtc
        Dim wall = Date.SpecifyKind(asWritten + TimeZoneInfo.Local.GetUtcOffset(asWritten), DateTimeKind.Utc)
        e.TimeUtc = wall - TimeZoneInfo.Local.GetUtcOffset(Date.UtcNow)
        e.OtherTimeUtc = If(value.Contains("."c), e.TimeUtc, asWritten)
    End Sub

    ''' <summary>
    ''' "Deflate:Maximum", "AES-256 Deflate", "ZipCrypto Store", "LZMA2:24", "BCJ2 LZMA:25 …". ZIP has a hint for the level
    ''' (not every program writes it); 7z has only the method and the dictionary.
    ''' </summary>
    Private Shared Sub ReadMethod(e As Entry, value As String, info As ArchiveInfo)
        If value.Contains("ZipCrypto") Then info.ZipCrypto = True
        For Each part In value.Split(" "c)
            Dim bits = part.Split(":"c), extra = If(bits.Length > 1, bits(1), "")
            Select Case bits(0).ToUpperInvariant()
                Case "STORE", "COPY" : e.Method = "Copy" : e.Level = 0
                Case "DEFLATE", "DEFLATE64", "BZIP2", "PPMD"
                    e.Method = bits(0)
                    If extra = "Maximum" Then e.Level = 5
                    If extra = "Fast" OrElse extra = "Fastest" Then e.Level = 1
                Case "LZMA", "LZMA2"
                    e.Method = bits(0).ToUpperInvariant()
                    Dim m = System.Text.RegularExpressions.Regex.Match(extra, "^(\d+)([kmg]?)$")
                    If m.Success Then
                        Dim n = Long.Parse(m.Groups(1).Value)
                        Select Case m.Groups(2).Value
                            Case "" : e.DictBytes = If(n < 40, 1L << CInt(n), n)
                            Case "k" : e.DictBytes = n << 10
                            Case "m" : e.DictBytes = n << 20
                            Case Else : e.DictBytes = n << 30
                        End Select
                    End If
            End Select
        Next
    End Sub

    Public Overrides Function Add(archive As String, folder As String, names As IReadOnlyList(Of String), prefix As String, password As String,
                                  how As Packing, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Dim zip = KindByName(archive).GetValueOrDefault(ArchiveKind.Zip) = ArchiveKind.Zip
        If File.Exists(archive) Then zip = KindOf(archive).GetValueOrDefault(ArchiveKind.Zip) = ArchiveKind.Zip
        If zip AndAlso password.Any(Function(c) AscW(c) > 126) Then
            Throw New SyncException(T("Το 7-Zip γράφει σε ZIP μόνο κωδικούς με λατινικά γράμματα, αριθμούς και σύμβολα. Δεν πείραξα τίποτα.", "7-Zip can only write ZIP passwords made of Latin letters, digits and symbols. Nothing was touched."))
        End If
        ' 7-Zip has no "put it under this folder": it stores the names it is given. So it is started one level up, when the
        ' folder has the right name, else from a temporary copy of the files under that name.
        Dim work = folder, copy = ""
        If prefix <> "" Then
            Dim parent = Path.GetDirectoryName(folder)
            If parent IsNot Nothing AndAlso Path.GetFileName(folder).Equals(prefix, StringComparison.OrdinalIgnoreCase) Then
                work = parent
            Else
                copy = Path.Combine(Path.GetDirectoryName(archive), Paths.TempMark & Guid.NewGuid().ToString("N").Substring(0, 8))
                work = copy
            End If
        End If
        Try
            ' A folder in the list brings all its contents along, so only empty ones are named. The others appear by themselves.
            Dim list = names.Where(Function(n)
                                       Dim d = Paths.Under(folder, n)
                                       Return Not Directory.Exists(d) OrElse Not Directory.EnumerateFileSystemEntries(d).Any()
                                   End Function).Select(Function(n) If(prefix = "", n, prefix & "\" & n)).ToList()
            If list.Count = 0 Then Return New ToolRun()
            If copy <> "" Then CopyUnder(copy, prefix, folder, names, ct)
            Return WithList(list, Utf8,
                Function(f)
                    Dim a As New List(Of String) From {"a", If(zip, "-tzip", "-t7z"), "-mx=" & {0, 1, 3, 5, 7, 9}(how.Level)}
                    If zip Then a.Add("-mcu=on")
                    If how.Level > 0 Then
                        If zip AndAlso {"Deflate64", "BZip2", "LZMA"}.Contains(how.Method) Then a.Add("-mm=" & how.Method)
                        If Not zip AndAlso {"LZMA", "PPMD", "BZip2"}.Contains(how.Method) Then a.Add("-m0=" & how.Method)
                    End If
                    If password <> "" Then a.Add(If(zip, If(how.ZipCrypto, "-mem=ZipCrypto", "-mem=AES256"), "-mhe=" & If(how.HideNames, "on", "off")))
                    a.AddRange({"-i@" & f, "--", archive})
                    Return Run(work, a, password, ct, onPercent)
                End Function)
        Finally
            If copy <> "" Then
                Try
                    If Directory.Exists(copy) Then
                        For Each f In Directory.EnumerateFiles(copy, "*", SearchOption.AllDirectories) : File.SetAttributes(f, FileAttributes.Normal) : Next
                        Directory.Delete(copy, True)
                    End If
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                End Try
            End If
        End Try
    End Function

    Private Shared Sub CopyUnder(root As String, prefix As String, folder As String, names As IReadOnlyList(Of String), ct As CancellationToken)
        Engine.NeedSpace(Path.GetDirectoryName(root), 2 * names.Select(Function(n) New FileInfo(Paths.Under(folder, n))).Where(Function(f) f.Exists).Sum(Function(f) f.Length))
        For Each n In names
            ct.ThrowIfCancellationRequested()
            Dim src = Paths.Under(folder, n), dst = Paths.Under(root, prefix & "\" & n)
            Try
                If Directory.Exists(src) Then
                    Directory.CreateDirectory(dst)
                Else
                    Directory.CreateDirectory(Path.GetDirectoryName(dst))
                    File.Copy(src, dst)
                End If
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                ' Not copied = not added; the check after the job reports it.
            End Try
        Next
    End Sub

    Public Overrides Function Delete(archive As String, names As IReadOnlyList(Of String), password As String, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Return WithList(names, Utf8, Function(f) Run(Path.GetDirectoryName(archive), {"d", "-i@" & f, "--", archive}, password, ct, onPercent))
    End Function

    Public Overrides Function Extract(archive As String, names As IReadOnlyList(Of String), dest As String, password As String,
                                      ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Dim r = WithList(names, Utf8, Function(f) Run(Path.GetDirectoryName(archive), {"x", "-aoa", "-snl-", "-o" & dest, "-i@" & f, "--", archive}, password, ct, onPercent))
        ' Damaged files are deleted by hand: 7-Zip can leave a broken one behind.
        If r.Code = 2 AndAlso Not r.BadPassword AndAlso (r.Output.Contains("Data Error") OrElse r.Output.Contains("CRC Failed")) Then
            For Each m As System.Text.RegularExpressions.Match In System.Text.RegularExpressions.Regex.Matches(r.Output, "ERROR: (?:Data Error|CRC Failed)[^:\r\n]*: ([^\r\n]+)")
                If Paths.IsSafe(m.Groups(1).Value.Replace("/"c, "\"c)) Then File.Delete(Path.Combine(dest, m.Groups(1).Value))
            Next
            r.Failed = False
        End If
        Return r
    End Function

    Public Overrides Function Test(archive As String, only As IReadOnlyList(Of String), password As String, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        If only Is Nothing Then Return Run(Path.GetDirectoryName(archive), {"t", "--", archive}, password, ct, onPercent)
        Return WithList(only, Utf8, Function(f) Run(Path.GetDirectoryName(archive), {"t", "-i@" & f, "--", archive}, password, ct, onPercent))
    End Function

    Public Overrides Function Explain(r As ToolRun) As String
        If r.BadPassword Then Return " (" & T("λάθος κωδικός", "wrong password") & ")."
        If r.Code = 8 Then Return " (" & T("δεν φτάνει η μνήμη", "not enough memory") & ")."
        Dim line = r.Output.Split(ControlChars.Lf).Select(Function(l) l.Trim()).FirstOrDefault(Function(l) l.StartsWith("ERROR: ", StringComparison.Ordinal) AndAlso l.Length > 7)
        Return " (" & If(line Is Nothing, T("κωδικός ", "code ") & r.Code, line.Substring(7)) & ")."
    End Function
End Class
