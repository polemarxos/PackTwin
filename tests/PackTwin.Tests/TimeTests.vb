Imports System.IO
Imports System.Threading
Imports Xunit
''' <summary>Not a test: shows how far off the times are. Runs only when ETA_OUT names a file for the results.</summary>
Public Class TimeTests
    Private Shared ReadOnly Rar As String = If(Environment.GetEnvironmentVariable("RAR_EXE"), "/usr/bin/rar")

    ''' <summary>Texts that shrink, "photos" that don't, and thousands of small files.</summary>
    Private Shared Sub Make(root As String)
        Dim r As New Random(3), pool As New System.Text.StringBuilder()
        Dim words = Enumerable.Range(0, 20000).Select(Function(i) New String(Enumerable.Range(0, r.Next(2, 11)).Select(Function(n) "etaoinshrdlucmfwypvbgkqjxz"(CInt(Math.Floor(26 * r.NextDouble() * r.NextDouble())))).ToArray())).ToArray()
        While pool.Length < 24000000 : pool.Append(words(CInt(Math.Floor(20000 ^ r.NextDouble())) - 1)).Append(" "c) : End While
        Dim all = System.Text.Encoding.ASCII.GetBytes(pool.ToString())
        Dim text = Sub(name As String, size As Integer)
                       Directory.CreateDirectory(Path.GetDirectoryName(name))
                       File.WriteAllBytes(name, all.AsSpan(r.Next(all.Length - size), size).ToArray())
                   End Sub
        For i = 10 To 69 : text($"{root}/text/d{i}.txt", 2000000) : Next
        For i = 10 To 29
            text($"{root}/mixed/d{i}.txt", 2000000)
            Dim photo(4999999) As Byte : r.NextBytes(photo) : File.WriteAllBytes($"{root}/mixed/p{i}.jpg", photo)
        Next
        For i = 0 To 7999 : text($"{root}/small/s{i \ 1000}/f{i}.txt", r.Next(500, 9000)) : Next
    End Sub

    Private Shared Sub CopyAll(a As String, b As String)
        For Each f In Directory.GetFiles(a, "*", SearchOption.AllDirectories)
            Dim t = Path.Combine(b, Path.GetRelativePath(a, f)) : Directory.CreateDirectory(Path.GetDirectoryName(t)) : File.Copy(f, t)
        Next
    End Sub
    <Fact> Public Sub Measure()
        Dim out = Environment.GetEnvironmentVariable("ETA_OUT"), root = Path.Combine(Path.GetTempPath(), "packtwin-time")
        If out = "" Then Return
        If Directory.Exists(root) Then Directory.Delete(root, True)
        Make(root & "/data")
        File.AppendAllText(out, $"cores {Environment.ProcessorCount}, probe {SpeedBook.ProbeSeconds:0.0000}" & vbLf)
        For Each k In {ArchiveKind.Rar, ArchiveKind.Zip, ArchiveKind.SevenZip, ArchiveKind.Omni}.Where(Function(x) x <> ArchiveKind.Omni OrElse Environment.GetEnvironmentVariable("OMNI_ENGINE") <> "")
            Dim book As New SpeedBook(New Dictionary(Of String, Double()))
            For Each job In {"text new", "mixed new", "small new", "text change", "text folder", "small folder", "mixed new"}
                Dim p = job.Split(" "c), f = root & "/f", a = root & "/x" & ArchiveTool.EndingOf(k)
                If Directory.Exists(f) Then Directory.Delete(f, True)
                File.Delete(a)
                Directory.CreateDirectory(f)
                CopyAll(root & "/data/" & p(0), f)
                Dim tool As ArchiveTool = If(k = ArchiveKind.Rar, DirectCast(New RarTool(Rar, Rar), ArchiveTool),
                    If(k = ArchiveKind.Omni, DirectCast(New OmniTool(Environment.GetEnvironmentVariable("OMNI_ENGINE")), ArchiveTool), New SevenTool(If(Environment.GetEnvironmentVariable("SEVEN_EXE"), "/usr/local/bin/7zz"))))
                Dim e As New Engine(Function(q) tool, Sub(l) l.ToList().ForEach(Sub(y) File.Delete(y)), book), quiet As New Engine(Function(q) tool, Sub(l) l.ToList().ForEach(Sub(y) File.Delete(y)), New SpeedBook(New Dictionary(Of String, Double())))
                Dim none = CancellationToken.None, d = Direction.FolderToRar
                If p(1) <> "new" Then quiet.Sync(quiet.Compare(f, a, "", Nothing, False, none, Sub(q) Return), d, True, "", False, none, Sub(q) Return)
                If p(1) = "change" Then
                    For i = 10 To 19 : File.AppendAllText(f & "/d" & i & ".txt", "changed") : Next
                    File.Delete(f & "/d30.txt")
                ElseIf p(1) = "folder" Then
                    Directory.Delete(f, True) : Directory.CreateDirectory(f) : d = Direction.RarToFolder
                End If
                Dim r = e.Compare(f, a, "", Nothing, False, none, Sub(q) Return), fore = e.Forecast(r, d, True, False, -1).Seconds
                Dim seen As New List(Of (T As Double, P As Double, L As Double)), c = Diagnostics.Stopwatch.StartNew()
                e.Sync(r, d, True, "", False, none, Sub(q) seen.Add((c.Elapsed.TotalSeconds, q.Percent, q.SecondsLeft)))
                Dim all = c.Elapsed.TotalSeconds, line = $"{k,-9}{job,-13}{all,6:0.0}s forecast {100 * (fore / all - 1),5:0}% |"
                For Each at In {0.1, 0.25, 0.5, 0.75, 0.9}
                    Dim s = seen.Where(Function(x) x.T <= at * all).LastOrDefault(), left = s.L - (at * all - s.T)
                    line &= $" {100 * (left - (1 - at) * all) / all,5:0}"
                Next
                File.AppendAllText(out, line & vbLf)
            Next
        Next
    End Sub
End Class
