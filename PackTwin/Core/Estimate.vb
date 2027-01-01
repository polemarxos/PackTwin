Imports System.Diagnostics

''' <summary>One stage of a job and how much data it goes through.</summary>
Public Class Stage
    Public ReadOnly Key As String
    Public ReadOnly Bytes As Long
    Public Seconds As Double
    ''' <summary>What the archive already holds and is only carried over to the new file.</summary>
    Public ReadOnly Carried As Long
    Public Sub New(key As String, bytes As Long, Optional carried As Long = 0)
        Me.Key = key
        Me.Carried = carried
        Me.Bytes = bytes
    End Sub
End Class

''' <summary>Speeds of earlier jobs on this computer, in bytes per second.</summary>
Public Class SpeedBook
    Public ReadOnly Property Speeds As Dictionary(Of String, Double)
    Public Sub New(speeds As Dictionary(Of String, Double))
        Me.Speeds = speeds
    End Sub

    ''' <summary>Rough MB/s for the first time.</summary>
    Private Shared Function FirstGuess(key As String) As Double
        Select Case key
            Case "copy" : Return 400
            Case "delete", "check", "Rar0", "Zip0", "SevenZip0", "Omni0" : Return 300
            Case "Rar1" : Return 100
            Case "Rar2" : Return 50
            Case "Rar3" : Return 35
            Case "Rar4" : Return 28
            Case "Rar5" : Return 22
            Case "Zip1", "Zip2" : Return 250
            Case "Zip3" : Return 120
            Case "Zip4" : Return 45
            Case "Zip5" : Return 15
            Case "SevenZip1" : Return 120
            Case "SevenZip2" : Return 60
            Case "SevenZip3" : Return 20
            Case "SevenZip4" : Return 14
            Case "SevenZip5" : Return 10
            Case "Omni1", "Omni2" : Return 8
            Case "Omni3", "Omni4" : Return 4
            Case "Omni5" : Return 2
            Case "unpackOmni", "testOmni" : Return 15
            Case Else : Return 150 ' unpacking, testing
        End Select
    End Function

    Public Function Knows(key As String) As Boolean
        SyncLock Speeds : Return Speeds.ContainsKey(key) : End SyncLock
    End Function

    Public Function Guess(s As Stage) As Double
        Dim v = FirstGuess(s.Key) * 1048576
        SyncLock Speeds
            Dim known As Double
            If Speeds.TryGetValue(s.Key, known) AndAlso known > 1000 Then v = known
        End SyncLock
        Return 0.15 + s.Bytes / v + If(s.Carried > 0, Guess(New Stage("copy", s.Carried)) - 0.15, 0)
    End Function

    Public Sub Learn(s As Stage, seconds As Double)
        If s.Carried > 10 * s.Bytes Then
            Learn("copy", s.Carried, seconds)
        ElseIf s.Carried <= 3 * s.Bytes Then
            Learn(s.Key, s.Bytes, Math.Max(seconds * 0.3, seconds - If(s.Carried > 0, Guess(New Stage("copy", s.Carried)), 0)))
        End If
    End Sub

    Public Sub Learn(key As String, bytes As Long, seconds As Double)
        If bytes < 4 * 1048576 OrElse seconds < 0.3 Then Return ' too small to say anything
        SyncLock Speeds
            Dim old As Double, v = bytes / seconds
            Speeds(key) = If(Speeds.TryGetValue(key, old), old * 0.5 + v * 0.5, v)
        End SyncLock
    End Sub
End Class

''' <summary>Turns the percent of each stage into one bar and a time for the whole job.</summary>
Public Class JobMeter
    Private ReadOnly _stages As List(Of Stage), _book As SpeedBook, _report As Action(Of ProgressInfo)
    Private ReadOnly _clock As New Stopwatch()
    Private _at As Integer = -1, _text As String = "", _doneSeconds As Double, _shown As Double, _base As Double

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
        Finish()
        _at = _stages.FindIndex(_at + 1, Function(s) s.Key = key)
        If _at < 0 Then Throw New InvalidOperationException("stage " & key)
        _text = text
        _base = 0
        _clock.Restart()
        Advance(0)
    End Sub

    Public Sub Advance(percent As Double)
        Dim s = _stages(_at), spent = _clock.Elapsed.TotalSeconds, raw = Math.Min(1, percent / 100)
        ' What the archive already holds counts as done at once, in a jump. The real speed is seen only after that.
        If spent < 1 Then _base = raw
        Dim f = If(_base >= 1, 1, (raw - _base) / (1 - _base))
        ' Early on the expected speed counts more, later the real one.
        Dim measured = If(f > 0.005, spent / f, s.Seconds)
        Dim trust = Math.Min(1, f * 8) * Math.Min(1, spent / 3)
        Dim whole = Math.Max(spent, s.Seconds * (1 - trust) + measured * trust)
        Dim left = Math.Max(0, whole - If(f > 0.005, whole * f, spent))
        Dim later = _stages.Skip(_at + 1).Sum(Function(x) x.Seconds)
        Dim part = If(whole > 0, If(f > 0, f, Math.Min(0.9, spent / whole)), 0)
        Dim now = 100 * (_doneSeconds + whole * part) / Math.Max(0.001, _doneSeconds + whole + later)
        _shown = Math.Min(99.9, Math.Max(_shown, now)) ' never goes back
        _report(New ProgressInfo With {.Text = _text, .Percent = _shown, .SecondsLeft = left + later})
    End Sub

    Public Sub Finish()
        If _at < 0 OrElse Not _clock.IsRunning Then Return
        _clock.Stop()
        Dim s = _stages(_at)
        _book.Learn(s, _clock.Elapsed.TotalSeconds)
        _doneSeconds += _clock.Elapsed.TotalSeconds
    End Sub
End Class
