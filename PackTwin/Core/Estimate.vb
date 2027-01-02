Imports System.Diagnostics
Imports System.IO
Imports System.IO.Compression

''' <summary>A file a stage goes through. Packed = already compressed inside (photos, video, archives): such files take another time.</summary>
Public Structure Load
    Public Size As Long
    Public Packed As Boolean
    Public Sub New(size As Long, packed As Boolean)
        Me.Size = size
        Me.Packed = packed
    End Sub

    Private Shared ReadOnly Endings As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase) From {
        ".jpg", ".jpeg", ".png", ".gif", ".webp", ".heic", ".heif", ".avif", ".jxl", ".cr2", ".cr3", ".nef", ".arw", ".orf", ".rw2",
        ".mp4", ".m4v", ".mkv", ".avi", ".mov", ".wmv", ".webm", ".flv", ".mpg", ".mpeg", ".ts", ".m2ts", ".vob", ".3gp",
        ".mp3", ".m4a", ".m4b", ".aac", ".ogg", ".opus", ".wma", ".flac", ".ape", ".ac3", ".dts",
        ".zip", ".rar", ".7z", ".gz", ".bz2", ".xz", ".zst", ".br", ".cab", ".omni", ".cbz", ".cbr", ".epub", ".jar", ".apk", ".msi", ".msix", ".iso",
        ".docx", ".xlsx", ".pptx", ".odt", ".ods", ".odp", ".pdf", ".woff", ".woff2", ".pak", ".gpg"}
    Public Shared Function ByName(name As String) As Boolean
        Return Endings.Contains(Path.GetExtension(name))
    End Function
End Structure

''' <summary>One stage of a job and the files it goes through, in the order they are done.</summary>
Public Class Stage
    Public ReadOnly Key As String
    Public ReadOnly Files As IReadOnlyList(Of Load)
    Public Seconds As Double
    ''' <summary>What the archive already holds and is only carried over to the new file.</summary>
    Public ReadOnly Carried As Long
    Public Sub New(key As String, Optional files As IEnumerable(Of Load) = Nothing, Optional carried As Long = 0)
        Me.Key = key
        Me.Carried = carried
        Me.Files = If(files, Array.Empty(Of Load)()).ToList()
    End Sub

    ''' <summary>What time depends on: MB that shrink, MB that don't, thousands of files, MB carried over.</summary>
    Public Function Measure() As Double()
        Dim plain = 0.0, packed = 0.0
        For Each f In Files
            If f.Packed Then packed += f.Size Else plain += f.Size
        Next
        ' 7-Zip splits LZMA2 in large pieces, and few pieces keep only few cores busy.
        Dim cores = Math.Min(Environment.ProcessorCount, 16), busy = 1.0
        If Key Like "SevenZip[2-5]" Then busy = Math.Pow(Math.Min(cores, 2 * (1 + Math.Floor((plain + packed) / (128 * 1048576.0)))) / 2, 0.8)
        Return {plain / 1048576 / busy, packed / 1048576 / busy, Files.Count / 1000.0, Carried / 1048576.0}
    End Function
End Class

''' <summary>How long each kind of work takes on this computer: begins with measured values for a typical one and learns from every job.</summary>
Public Class SpeedBook
    ''' <summary>For each key the sums of a least-squares fit: 16 products of the four measures, then 4 with the time.</summary>
    Public ReadOnly Property Learned As Dictionary(Of String, Double())
    Private Shared _probe As Double
    Public Sub New(learned As Dictionary(Of String, Double()))
        Me.Learned = learned
    End Sub

    ''' <summary>Seconds per MB that shrinks, per MB that doesn't, per 1000 files and per MB carried over. Measured on two cores of 2.3 GHz.</summary>
    Private Shared Function Start(key As String) As Double()
        Dim v As Double(), cores = 0.0 ' how much more cores help
        Select Case key
            Case "Rar1" : v = {0.012, 0.022} : cores = 0.7
            Case "Rar2" : v = {0.027, 0.06} : cores = 0.7
            Case "Rar3" : v = {0.04, 0.065} : cores = 0.7
            Case "Rar4" : v = {0.059, 0.09} : cores = 0.7
            Case "Rar5" : v = {0.074, 0.095} : cores = 0.7
            Case "Zip1", "Zip2" : v = {0.007, 0.012} : cores = 0.8
            Case "Zip3" : v = {0.032, 0.014} : cores = 0.9
            Case "Zip4" : v = {0.072, 0.033} : cores = 0.9
            Case "Zip5" : v = {0.18, 0.168} : cores = 0.9
            Case "SevenZip1" : v = {0.0145, 0.052} : cores = 0.7
            Case "SevenZip2" : v = {0.057, 0.318}
            Case "SevenZip3" : v = {0.226, 0.066}
            Case "SevenZip4" : v = {0.235, 0.073}
            Case "SevenZip5" : v = {0.25, 0.075}
            Case "Omni1", "Omni2" : v = {0.24, 0.24} : cores = 0.9
            Case "Omni3", "Omni4" : v = {0.8, 0.45} : cores = 0.9
            Case "Omni5" : v = {1.6, 1.8} : cores = 0.9
            Case "unpackOmni1", "unpackOmni2", "testOmni1", "testOmni2" : v = {0.045, 0.3} : cores = 0.9
            Case "unpackOmni3", "unpackOmni4", "testOmni3", "testOmni4" : v = {0.85, 0.3} : cores = 0.9
            Case "unpackOmni5", "testOmni5" : v = {1.4, 1.2} : cores = 0.9
            Case "unpackSevenZip", "testSevenZip" : v = {0.0037, 0.0015} : cores = 0.2
            Case Else : v = If(key.EndsWith("0"), {0.001, 0.001}, {0.003, 0.001})
        End Select
        Dim cpu = Probe() * Math.Pow(2 / Math.Min(Environment.ProcessorCount, 16), cores)
        Dim perFiles = If(key.StartsWith("unpack"), 0.8, If(key = "move", 0.6, If(key.StartsWith("test"), 0.05, If(key = "check", 0.03, 0.4))))
        If key Like "Omni#" Then perFiles = 1.2
        If key.StartsWith("unpackOmni") Then perFiles = 4
        Dim disk = If(key.StartsWith("test") OrElse key = "check", 0.0003, 0.0015)
        If Group(key) = 0 Then Return {0, 0, perFiles, 0.0025}
        Return {v(0) * cpu + disk, v(1) * cpu + disk, perFiles, 0.0025}
    End Function

    ''' <summary>How slow one core is against the computer the values above come from. Takes a tenth of a second, once.</summary>
    Private Shared Function Probe() As Double
        If _probe > 0 Then Return _probe
        Dim r As New Random(1), data(1048575) As Byte, best = Double.MaxValue
        For i = 0 To data.Length - 1
            data(i) = If(i > 5000 AndAlso r.Next(12) > 0, data(i - 1 - (i Mod 37) * 97), CByte(97 + r.Next(26)))
        Next
        For turn = 1 To 4
            Dim c = Stopwatch.StartNew()
            Using z As New DeflateStream(Stream.Null, CompressionLevel.Optimal) : z.Write(data, 0, data.Length) : End Using
            If turn > 1 Then best = Math.Min(best, c.Elapsed.TotalSeconds)
        Next
        _probe = Math.Clamp(best / ReferenceProbe, 0.2, 4)
        Return _probe
    End Function
    Public Shared ReadOnly Property ProbeSeconds As Double
        Get
            Return Probe() * ReferenceProbe
        End Get
    End Property
    Private Const ReferenceProbe = 0.0172

    Private Shared Function Group(key As String) As Integer
        Return If(key = "move" OrElse key = "check" OrElse key = "copy" OrElse key = "delete", 0, If(key.StartsWith("unpack") OrElse key.StartsWith("test"), 1, 2))
    End Function

    ''' <summary>How much slower or faster this computer is at it than the starting values say, one number for the key.</summary>
    Private Shared Function Overall(sums As Double(), w As Double(), expected As Double) As Double
        Dim a = 0.02, b = 0.02 * expected
        For i = 0 To 3
            b += sums(16 + i) * w(i)
            For k = 0 To 3 : a += sums(4 * i + k) * w(i) * w(k) : Next
        Next
        Return Math.Clamp(b / a, 0.05, 20)
    End Function

    ''' <summary>Seconds per measure for this key.</summary>
    Private Function Rates(key As String) As Double()
        Dim w = Start(key), g = 1.0
        SyncLock Learned
            ' What other work of the same kind has shown says something about work never done here.
            Dim near = Learned.Where(Function(x) x.Key <> key AndAlso Group(x.Key) = Group(key) AndAlso x.Value IsNot Nothing AndAlso x.Value.Length = 20).Select(Function(x) Math.Log(Overall(x.Value, Start(x.Key), 1))).ToList()
            If near.Count > 0 Then g = Math.Exp(near.Average())
            Dim s As Double() = Nothing
            If Not Learned.TryGetValue(key, s) OrElse s Is Nothing OrElse s.Length <> 20 Then Return w.Select(Function(x) x * g).ToArray()
            g = Overall(s, w, g)
            ' Now each measure for itself, held near the common number while the jobs seen so far don't tell them apart.
            Dim m(3, 4) As Double, hold = 0.03 / (g * g)
            For i = 0 To 3
                For k = 0 To 3 : m(i, k) = s(4 * i + k) * w(i) * w(k) : Next
                m(i, i) += hold
                m(i, 4) = s(16 + i) * w(i) + hold * g
            Next
            For i = 0 To 3 ' the matrix is positive definite, so no row exchange is needed
                For r = 0 To 3
                    If r = i Then Continue For
                    Dim f = m(r, i) / m(i, i)
                    For k = i To 4 : m(r, k) -= f * m(i, k) : Next
                Next
            Next
            Return Enumerable.Range(0, 4).Select(Function(i) w(i) * Math.Clamp(m(i, 4) / m(i, i), 0.1 * g, 8 * g)).ToArray()
        End SyncLock
    End Function

    Public Function Knows(key As String) As Boolean
        SyncLock Learned : Return Learned.ContainsKey(key) : End SyncLock
    End Function

    ''' <summary>Starting a program, when the stage needs one.</summary>
    Private Shared Function Fixed(key As String) As Double
        Return If(Group(key) = 0, 0.02, 0.1)
    End Function
    Public Function Guess(s As Stage) As Double
        Return Fixed(s.Key) + s.Measure().Zip(Rates(s.Key), Function(x, r) x * r).Sum()
    End Function

    Public Sub Learn(s As Stage, seconds As Double)
        If seconds < 0.1 Then Return ' too short to say anything
        Dim x = s.Measure(), t = seconds - Fixed(s.Key)
        If x.Sum() <= 0 Then Return
        SyncLock Learned
            Dim sums As Double() = Nothing
            If Not Learned.TryGetValue(s.Key, sums) OrElse sums Is Nothing OrElse sums.Length <> 20 Then sums = New Double(19) {}
            Dim weight = Math.Min(1, seconds / 5), fade = 1 - 0.3 * weight
            For i = 0 To 3
                For k = 0 To 3 : sums(4 * i + k) = sums(4 * i + k) * fade + weight * x(i) * x(k) / (t * t) : Next
                sums(16 + i) = sums(16 + i) * fade + weight * x(i) / t
            Next
            Learned(s.Key) = sums
        End SyncLock
    End Sub

    ''' <summary>Which part of the time is over when a part of the bytes is done. Photos and texts don't go at the same pace.</summary>
    Public Function Curve(s As Stage) As Func(Of Double, Double)
        Dim r = Rates(s.Key), bytes(s.Files.Count) As Double, time(s.Files.Count) As Double
        For i = 0 To s.Files.Count - 1
            Dim f = s.Files(i)
            bytes(i + 1) = bytes(i) + f.Size
            time(i + 1) = time(i) + f.Size / 1048576 * If(f.Packed, r(1), r(0)) + r(2) / 1000
        Next
        If bytes(s.Files.Count) <= 0 OrElse time(s.Files.Count) <= 0 Then Return Function(x) x
        Dim n = s.Files.Count
        Return Function(x)
                   Dim want = Math.Clamp(x, 0, 1) * bytes(n), i = Array.BinarySearch(bytes, want)
                   If i >= 0 Then Return time(i) / time(n)
                   i = Not i
                   If i > n Then Return 1
                   Return (time(i - 1) + (time(i) - time(i - 1)) * (want - bytes(i - 1)) / Math.Max(1, bytes(i) - bytes(i - 1))) / time(n)
               End Function
    End Function
End Class

''' <summary>Turns the percent of each stage into one bar and a time for the whole job.</summary>
Public Class JobMeter
    Private ReadOnly _stages As List(Of Stage), _book As SpeedBook, _report As Action(Of ProgressInfo), _gate As New Object
    Private ReadOnly _clock As New Stopwatch(), _whole As Stopwatch = Stopwatch.StartNew()
    Private ReadOnly _seen As New List(Of (Time As Double, Part As Double))
    Private _at As Integer = -1, _text As String = "", _doneSeconds As Double, _shown As Double, _base As Double, _raw As Double, _rawAt As Double
    Private _curve As Func(Of Double, Double), _left As Double = -1, _leftAt As Double
    ''' <summary>For a tool that tells by itself how many seconds it still needs; -1 = it doesn't know.</summary>
    Public Property Remaining As Func(Of Double)

    Public Sub New(stages As IEnumerable(Of Stage), book As SpeedBook, report As Action(Of ProgressInfo))
        _stages = stages.ToList()
        _book = book
        _report = report
        For Each s In _stages : s.Seconds = book.Guess(s) : Next
    End Sub

    Public Shared Function Total(stages As IEnumerable(Of Stage), book As SpeedBook) As Double
        Return stages.Sum(Function(s) book.Guess(s))
    End Function

    ''' <summary>Starts the next stage with this key; the one before it is finished.</summary>
    Public Sub Begin(key As String, text As String)
        SyncLock _gate
            Finish()
            _at = _stages.FindIndex(_at + 1, Function(s) s.Key = key)
            If _at < 0 Then Throw New InvalidOperationException("stage " & key)
            _text = text
            _base = 0 : _raw = 0 : _rawAt = 0
            _seen.Clear()
            ' The stages before have shown how fast this computer is.
            For Each s In _stages.Skip(_at) : s.Seconds = _book.Guess(s) : Next
            _curve = _book.Curve(_stages(_at))
            _clock.Restart()
            _left = -1 ' a stage that ended early or late is news, so no slow change here
            Advance(0)
        End SyncLock
    End Sub

    ''' <summary>May come from any thread, also again and again with the same percent: the time goes on.</summary>
    Public Sub Advance(percent As Double)
        SyncLock _gate
            If Not _clock.IsRunning Then Return
            Dim s = _stages(_at), spent = _clock.Elapsed.TotalSeconds, raw = Math.Clamp(percent / 100, 0, 1)
            If raw > _raw Then _raw = raw : _rawAt = spent
            ' What the archive already holds counts as done at once, in a jump. The real speed is seen only after that.
            If spent < 1 AndAlso s.Carried > 0 Then _base = _raw
            Dim f = If(_base >= 1, 1, (_raw - _base) / (1 - _base))
            ' Percents are whole numbers: between two of them the work goes on.
            If f > 0 AndAlso f < 1 AndAlso _rawAt > 0 Then f = Math.Min(1, f + Math.Min(0.009, f / _rawAt * (spent - _rawAt)))
            Dim part = _curve(f), own = If(Remaining Is Nothing, -1.0, Remaining.Invoke()), left As Double
            If own >= 0 Then
                left = own
            ElseIf part < 0.004 Then
                left = Math.Max(s.Seconds - spent, 0.05 * s.Seconds + 0.1 * spent)
            Else
                If _seen.Count = 0 OrElse spent - _seen.Last().Time >= 0.4 Then _seen.Add((spent, part))
                ' How much slower it goes than expected: since the start, and lately.
                Dim slow = spent / (part * s.Seconds), lately = slow
                Dim back = _seen.FindLastIndex(Function(x) x.Time <= spent * 0.6)
                If back >= 0 AndAlso part - _seen(back).Part > 0.03 Then lately = (spent - _seen(back).Time) / ((part - _seen(back).Part) * s.Seconds)
                Dim trust = Math.Min(1, part * 10) * Math.Min(1, spent / 3)
                left = (1 - part) * s.Seconds * (1 - trust + trust * (slow + Math.Clamp(lately, slow / 3, slow * 3)) / 2)
            End If
            left += _stages.Skip(_at + 1).Sum(Function(x) x.Seconds)
            ' Steady for the eye: goes down with the clock and comes round to a new value in some seconds.
            Dim t = _whole.Elapsed.TotalSeconds, gone = t - _leftAt
            If _left < 0 Then _left = left Else _left = Math.Max(0, _left - gone) : _left += (left - _left) * (1 - Math.Exp(-gone / Math.Clamp(t / 10, 0.02, 4)))
            _leftAt = t
            Dim now = 100 * (_doneSeconds + spent) / Math.Max(0.001, _doneSeconds + spent + _left)
            _shown = Math.Min(99.9, Math.Max(_shown, now)) ' never goes back
            _report(New ProgressInfo With {.Text = _text, .Percent = _shown, .SecondsLeft = _left})
        End SyncLock
    End Sub

    Public Sub Finish()
        SyncLock _gate
            If _at < 0 OrElse Not _clock.IsRunning Then Return
            _clock.Stop()
            _book.Learn(_stages(_at), _clock.Elapsed.TotalSeconds)
            _doneSeconds += _clock.Elapsed.TotalSeconds
        End SyncLock
    End Sub
End Class
