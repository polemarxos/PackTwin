Imports System.Diagnostics
Imports System.IO
Imports System.Text
Imports System.Threading

Public Class ToolRun
    Public Property Code As Integer
    Public Property Output As String = ""
    ''' <summary>It stopped; not just one file that could not be read.</summary>
    Public Property Failed As Boolean
    Public Property BadPassword As Boolean
End Class

''' <summary>What to use for new files.</summary>
Public Class Packing
    ''' <summary>0 = store … 5 = best.</summary>
    Public Property Level As Integer = 3
    ''' <summary>True when the level was read or tested from the archive, False when it is only the usual one.</summary>
    Public Property Known As Boolean
    ''' <summary>7z and ZIP method to keep, "" = the usual one.</summary>
    Public Property Method As String = ""
    Public Property DictBytes As Long
    Public Property HideNames As Boolean
    Public Property ZipCrypto As Boolean
    ''' <summary>Only when a RAR is made again: what the old one had.</summary>
    Public Property Solid As Boolean
    Public Property Recovery As Boolean
    Public Property CommentFrom As String = ""
    ''' <summary>Names to take out in the same pass, for a tool that can (InOnePass).</summary>
    Public Property Remove As IReadOnlyList(Of String) = Array.Empty(Of String)()
End Class

''' <summary>A command line program that reads and changes archives.</summary>
Public MustInherit Class ArchiveTool
    Public MustOverride Function List(archive As String, password As String, ct As CancellationToken) As ArchiveInfo
    ''' <summary>Adds the files of the list. workDir + name = the file; prefix goes in front of the name inside the archive.</summary>
    Public MustOverride Function Add(archive As String, folder As String, names As IReadOnlyList(Of String), prefix As String, password As String,
                                     how As Packing, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
    Public MustOverride Function Delete(archive As String, names As IReadOnlyList(Of String), password As String, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
    ''' <param name="names">Nothing = everything (only used for RAR).</param>
    Public MustOverride Function Extract(archive As String, names As IReadOnlyList(Of String), dest As String, password As String,
                                         ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
    ''' <param name="only">Names inside the archive, or Nothing for everything.</param>
    Public MustOverride Function Test(archive As String, only As IReadOnlyList(Of String), password As String, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
    Public MustOverride Function Explain(r As ToolRun) As String
    ''' <summary>Seconds the work at hand still takes, when the tool knows; else -1.</summary>
    Public Property SecondsLeft As Double = -1
    ''' <summary>True when Add also takes out Packing.Remove, and checks by itself what it writes.</summary>
    Public Overridable ReadOnly Property InOnePass As Boolean = False
    ''' <summary>Only for archives whose list has no checksums: works them out from the contents.</summary>
    Public Overridable Sub FillSums(arc As ArchiveInfo, entries As IReadOnlyList(Of Entry), password As String, ct As CancellationToken, onPercent As Action(Of Integer))
    End Sub

    Public Shared Function StampOf(file As String) As String
        Dim f As New FileInfo(file)
        Return If(f.Exists, f.Length & "|" & f.LastWriteTimeUtc.Ticks, "-")
    End Function

    ''' <summary>By contents for a file that exists, else by the ending of its name. Nothing = something else.</summary>
    Public Shared Function KindOf(file As String) As ArchiveKind?
        If IO.File.Exists(file) Then
            Dim b(7) As Byte
            Using fs As New FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete)
                Dim n = fs.Read(b, 0, 8)
                If n >= 6 AndAlso b(0) = &H37 AndAlso b(1) = &H7A AndAlso b(2) = &HBC AndAlso b(3) = &HAF Then Return ArchiveKind.SevenZip
                If n >= 7 AndAlso b(0) = &H52 AndAlso b(1) = &H61 AndAlso b(2) = &H72 AndAlso b(3) = &H21 Then Return ArchiveKind.Rar
                If n >= 4 AndAlso b(0) = &H50 AndAlso b(1) = &H4B AndAlso (b(2) = 3 OrElse b(2) = 5 OrElse b(2) = 7) Then Return ArchiveKind.Zip
                If n >= 4 AndAlso b(0) = &H4F AndAlso b(1) = &H4D AndAlso b(2) = &H4E AndAlso b(3) = &H49 Then Return ArchiveKind.Omni
            End Using
            Return Nothing
        End If
        Return KindByName(file)
    End Function

    Public Shared Function KindByName(file As String) As ArchiveKind?
        Select Case Path.GetExtension(If(file.EndsWith(".001", StringComparison.Ordinal), Path.GetFileNameWithoutExtension(file), file)).ToLowerInvariant()
            Case ".rar", ".cbr" : Return ArchiveKind.Rar
            Case ".zip", ".cbz" : Return ArchiveKind.Zip
            Case ".7z", ".cb7" : Return ArchiveKind.SevenZip
            Case ".omni" : Return ArchiveKind.Omni
        End Select
        Return Nothing
    End Function

    Public Shared Function KindName(k As ArchiveKind?) As String
        If Not k.HasValue Then Return ""
        Return {"RAR", "ZIP", "7z", "OMNI"}(k.Value)
    End Function
    Public Shared Function EndingOf(k As ArchiveKind) As String
        Return {".rar", ".zip", ".7z", ".omni"}(k)
    End Function

    ''' <summary>Writes the names to a list file, runs work with it, removes it.</summary>
    Protected Shared Function WithList(names As IEnumerable(Of String), enc As Encoding, work As Func(Of String, ToolRun)) As ToolRun
        Dim file = Path.Combine(Path.GetTempPath(), Paths.TempMark & Guid.NewGuid().ToString("N").Substring(0, 8) & ".txt")
        Try
            Using w As New StreamWriter(file, False, enc)
                For Each n In names : w.Write(Paths.Native(n) & vbCrLf) : Next
            End Using
            Return work(file)
        Finally
            Try
                IO.File.Delete(file)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            End Try
        End Try
    End Function

    Protected Shared Function Launch(program As String, workDir As String, args As IEnumerable(Of String), input As String, inputEncoding As Encoding,
                                     ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Dim psi As New ProcessStartInfo(program) With {
            .UseShellExecute = False, .CreateNoWindow = True, .WorkingDirectory = workDir,
            .RedirectStandardInput = True, .RedirectStandardOutput = True, .RedirectStandardError = True,
            .StandardOutputEncoding = New UTF8Encoding(False), .StandardErrorEncoding = New UTF8Encoding(False), .StandardInputEncoding = inputEncoding}
        For Each a In args : psi.ArgumentList.Add(a) : Next
        ct.ThrowIfCancellationRequested()
        Using p = Process.Start(psi)
            Using ct.Register(Sub()
                                  Try
                                      p.Kill(True)
                                  Catch ex As Exception
                                  End Try
                              End Sub)
                Try
                    If input <> "" Then p.StandardInput.Write(input & vbCrLf)
                    p.StandardInput.Close()
                Catch ex As IOException
                End Try
                Dim sb As New StringBuilder(), errTask = p.StandardError.ReadToEndAsync(), buf(8191) As Char, meter As New PercentReader(), ended As New ManualResetEvent(False)
                ' Also between two percents, so a long one makes the time left longer.
                Dim beat As New Timer(Sub(x) onPercent?.Invoke(Math.Max(0, meter.Value)), Nothing, 500, 500)
                Try
                Do
                    Dim n = p.StandardOutput.Read(buf, 0, buf.Length)
                    If n = 0 Then Exit Do
                    sb.Append(buf, 0, n)
                    If onPercent IsNot Nothing Then
                        For i = 0 To n - 1
                            If meter.Feed(buf(i)) Then onPercent(meter.Value)
                        Next
                    End If
                Loop
                p.WaitForExit()
                Finally
                    beat.Dispose(ended) : ended.WaitOne() : ended.Dispose()
                End Try
                ct.ThrowIfCancellationRequested()
                Return New ToolRun With {.Code = p.ExitCode, .Output = sb.ToString() & vbLf & errTask.Result}
            End Using
        End Using
    End Function
End Class

''' <summary>Finds "42%" in the output. Only at the start of a line or after backspaces: file names can have a % too.</summary>
Public Class PercentReader
    Private _fresh As Boolean = True, _digits As String = ""
    Public Property Value As Integer = -1
    Public Function Feed(c As Char) As Boolean
        If c = ControlChars.Cr OrElse c = ControlChars.Lf OrElse c = ControlChars.Back Then
            _fresh = True : _digits = ""
        ElseIf Not _fresh Then
            Return False
        ElseIf Char.IsAsciiDigit(c) Then
            _digits &= c
            If _digits.Length > 3 Then _fresh = False
        ElseIf c = "%"c AndAlso _digits <> "" Then
            _fresh = False
            Dim v = Integer.Parse(_digits)
            If v <= 100 AndAlso v > Value Then Value = v : Return True
        ElseIf c <> " "c OrElse _digits <> "" Then
            _fresh = False
        End If
        Return False
    End Function
End Class
