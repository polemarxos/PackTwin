Imports System.IO
Imports System.IO.Hashing
Imports System.Runtime.InteropServices
Imports System.Text
Imports System.Threading

''' <summary>OmniArchiver's .omni files, through its engine.dll. OmniEngine.vb is OmniArchiver's own module, unchanged.</summary>
Public Class OmniTool
    Inherits ArchiveTool

    Private Shared _dll As String = "", _ready As Boolean
    Private Shared ReadOnly _gate As New Object
    ''' <summary>Checksums by archive and file. The engine doesn't tell them, so they come from unpacking.</summary>
    Private ReadOnly _sums As New Dictionary(Of String, UInteger)

    Public Sub New(dll As String)
        SyncLock _gate
            _dll = dll
            If _ready Then Return
            NativeLibrary.SetDllImportResolver(GetType(OmniTool).Assembly, Function(name, asm, where) If(name = "engine", NativeLibrary.Load(_dll), IntPtr.Zero))
            _ready = True
        End SyncLock
    End Sub

    ''' <summary>Files go in, are replaced and go out in one pass, and the engine unpacks and compares every block while it writes it.</summary>
    Public Overrides ReadOnly Property InOnePass As Boolean = True

    ''' <summary>The format this engine writes. Engines before 0.8.0 can't open it.</summary>
    Public Const NewestFormat = 3
    ''' <summary>The number behind the four letters at the start of an .omni; 0 = can't be read.</summary>
    Public Shared Function FormatOf(file As String) As Integer
        Try
            Using fs As New FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                fs.Position = 4
                Return Math.Max(0, fs.ReadByte())
            End Using
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Return 0
        End Try
    End Function

    ''' <summary>PackTwin has six levels, the engine four.</summary>
    Public Shared Function ToEngine(level As Integer) As OmniEngine.Level
        Return {OmniEngine.Level.Store, OmniEngine.Level.Fast, OmniEngine.Level.Fast, OmniEngine.Level.Normal, OmniEngine.Level.Normal, OmniEngine.Level.Best}(level)
    End Function
    Private Shared Function FromEngine(level As OmniEngine.Level?) As Integer
        Return If(level.HasValue, {0, 2, 3, 5}(CInt(level.Value)), -1)
    End Function

    Private Shared Function Open(archive As String, password As String) As OmniEngine.Archive
        Try
            Return New OmniEngine.Archive(archive, password)
        Catch ex As OmniEngine.EngineException
            If ex.Code = "password" Then Throw New PasswordNeededException(password <> "")
            Throw New SyncException(Words(ex.Code) & ".")
        Catch ex As Exception When TypeOf ex Is DllNotFoundException OrElse TypeOf ex Is BadImageFormatException OrElse TypeOf ex Is EntryPointNotFoundException
            Throw New SyncException(T("Δεν φορτώνει η μηχανή του .omni: ", "The .omni engine can't be loaded: ") & ex.Message)
        End Try
    End Function

    ''' <summary>One job of the engine, with percent and stop.</summary>
    Private Function Run(ct As CancellationToken, onPercent As Action(Of Integer), body As Func(Of OmniEngine.Job, List(Of String))) As ToolRun
        ct.ThrowIfCancellationRequested()
        Dim job As New OmniEngine.Job(), last = -1, gate As New Object(), ended As New ManualResetEvent(False)
        Dim look = Sub(state As Object)
                       If Not Monitor.TryEnter(gate) Then Return
                       Try
                           Dim p = CInt(Math.Floor(job.Progress().Percent))
                           SecondsLeft = job.RemainingSeconds()
                           If onPercent IsNot Nothing Then last = Math.Max(last, p) : onPercent(last)
                       Finally
                           Monitor.Exit(gate)
                       End Try
                   End Sub
        Dim watch As New Timer(Sub(s) look(s), Nothing, 100, 150)
        Try
            Using ct.Register(Sub() job.RequestStop())
                Dim bad = body(job)
                ct.ThrowIfCancellationRequested()
                Return New ToolRun With {.Code = If(bad.Count = 0, 0, 1), .Output = String.Join(vbLf, bad)}
            End Using
        Catch ex As OmniEngine.EngineException
            ct.ThrowIfCancellationRequested()
            Return New ToolRun With {.Code = 2, .Output = Words(ex.Code), .Failed = True, .BadPassword = ex.Code = "password"}
        Finally
            watch.Dispose(ended) : ended.WaitOne() : ended.Dispose()
            SecondsLeft = -1
        End Try
    End Function

    Private Shared Function Words(code As String) As String
        Select Case code
            Case "password" : Return T("λάθος κωδικός", "wrong password")
            Case "damaged" : Return T("Το αρχείο είναι χαλασμένο. Αν έχει recovery record, το επισκευάζει το OmniArchiver", "The archive is damaged. If it has a recovery record, OmniArchiver can repair it")
            Case "notours" : Return T("Δεν είναι αρχείο .omni", "This is not an .omni archive")
            Case "newer" : Return T("Φτιάχτηκε με νεότερη έκδοση του OmniArchiver από αυτήν που ξέρει το PackTwin", "It was made with a newer OmniArchiver than PackTwin knows")
            Case "old" : Return T("Φτιάχτηκε με παλιά δοκιμαστική μορφή .omni, που δεν ανοίγει πια", "It was made with an old experimental .omni format that can't be opened any more")
            Case "open" : Return T("Το αρχείο δεν διαβάζεται, ίσως είναι ανοιχτό σε άλλο πρόγραμμα", "The file can't be read, maybe it is open in another program")
            Case "memory" : Return T("Δεν φτάνει η μνήμη. Κλείσε άλλα προγράμματα ή διάλεξε μικρότερη συμπίεση", "Not enough memory. Close other programs or choose a lower compression")
            Case "write" : Return T("Το γράψιμο σταμάτησε, μάλλον γέμισε ο δίσκος", "Writing stopped, the disk is probably full")
            Case "create" : Return T("Δεν γίνεται να γραφτεί αρχείο εκεί", "A file can't be written there")
            Case "replace" : Return T("Το αρχείο είναι ανοιχτό σε άλλο πρόγραμμα", "The file is open in another program")
        End Select
        Return T("Η μηχανή του .omni σταμάτησε: ", "The .omni engine stopped: ") & code
    End Function

    Public Overrides Function Explain(r As ToolRun) As String
        Dim lines = r.Output.Split({vbLf(0)}, StringSplitOptions.RemoveEmptyEntries)
        Return " (" & If(r.Failed OrElse lines.Length = 0, r.Output, T("με πρόβλημα: ", "with a problem: ") & String.Join(", ", lines.Take(3)) & If(lines.Length > 3, "…", "")) & ")."
    End Function

    Private Shared Function Rel(e As OmniEngine.Entry) As String
        Return e.Name.Replace("/"c, "\"c).TrimEnd("\"c)
    End Function
    Private Shared Function Pick(a As OmniEngine.Archive, names As IEnumerable(Of String)) As List(Of OmniEngine.Entry)
        Dim want As New HashSet(Of String)(names, StringComparer.Ordinal)
        Return a.Entries.Where(Function(e) want.Contains(Rel(e))).ToList()
    End Function

    Public Overrides Function List(archive As String, password As String, ct As CancellationToken) As ArchiveInfo
        Dim stamp = StampOf(archive)
        Using a = Open(archive, password)
            Return New ArchiveInfo With {
                .Exists = True, .Kind = ArchiveKind.Omni, .FilePath = archive, .Stamp = stamp, .AnyEncrypted = a.Encrypted, .HeadersEncrypted = a.Encrypted,
                .HasRecovery = a.Recovery > 0, .SavedLevel = FromEngine(a.Level),
                .Entries = a.Entries.Select(Function(e)
                                                Dim x As New Entry With {.Rel = Rel(e), .IsDir = e.IsFolder, .Size = e.Size, .Encrypted = a.Encrypted}
                                                If e.Modified.HasValue Then x.TimeUtc = e.Modified.Value.ToUniversalTime()
                                                x.OtherTimeUtc = x.TimeUtc
                                                Return x
                                            End Function).ToList()}
        End Using
    End Function

    ''' <summary>Also takes out how.Remove, in the same pass. No names = only takes out.</summary>
    Public Overrides Function Add(archive As String, folder As String, names As IReadOnlyList(Of String), prefix As String, password As String,
                                  how As Packing, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Dim files = names.Select(Function(n) (Disk:=Paths.Under(folder, n), Name:=If(prefix = "", n, prefix & "\" & n).Replace("\"c, "/"c))).ToList()
        Dim o = OmniEngine.Defaults(), note = ""
        If File.Exists(archive) Then
            Using a = Open(archive, password)
                o = a.OwnOptions(o) : o.Level = ToEngine(how.Level) : o.Password = password
                Dim out As New HashSet(Of String)(how.Remove, StringComparer.OrdinalIgnoreCase)
                out.UnionWith(files.Select(Function(f) f.Name.Replace("/"c, "\"c)))
                Dim keep = a.Entries.Select(Function(e) Not out.Contains(Rel(e))).ToArray()
                Dim list = Encoding.UTF8.GetBytes(String.Concat(files.Select(Function(f) f.Disk & vbLf & f.Name & vbLf)) & ChrW(0))
                Return Run(ct, onPercent, Function(j) a.Rewrite(keep, list, o, j))
            End Using
        End If
        If how.CommentFrom <> "" Then
            Using a = Open(how.CommentFrom, password) : o = a.OwnOptions(o) : note = a.Comment : End Using
        End If
        o.Level = ToEngine(how.Level) : o.Password = password
        Dim r = Run(ct, onPercent, Function(j) OmniEngine.Pack(archive, files, o, j))
        If note <> "" AndAlso Not r.Failed AndAlso File.Exists(archive) Then
            Using a = Open(archive, password)
                Dim c = Run(ct, Nothing, Function(j)
                                             a.SetComment(note, j)
                                             Return New List(Of String)
                                         End Function)
                If c.Failed Then Return c
            End Using
        End If
        Return r
    End Function

    Public Overrides Function Delete(archive As String, names As IReadOnlyList(Of String), password As String, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Using a = Open(archive, password)
            Dim o = a.OwnOptions(OmniEngine.Defaults()), gone = Pick(a, names)
            o.Password = password
            Return Run(ct, onPercent, Function(j)
                                          a.Delete(gone, o, j)
                                          Return New List(Of String)
                                      End Function)
        End Using
    End Function

    Public Overrides Function Extract(archive As String, names As IReadOnlyList(Of String), dest As String, password As String,
                                      ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Using a = Open(archive, password)
            Dim which = Pick(a, names)
            If which.Count = 0 Then Return New ToolRun()
            Dim r = Run(ct, onPercent, Function(j) a.Extract(dest, j, which))
            ' A file that did not come out whole must not be taken for a good one.
            For Each bad In r.Output.Split({vbLf(0)}, StringSplitOptions.RemoveEmptyEntries)
                Dim n = bad.Replace("/"c, "\"c)
                If r.Code = 1 AndAlso which.Any(Function(e) Rel(e).Equals(n, StringComparison.OrdinalIgnoreCase)) Then File.Delete(Paths.Under(dest, n))
            Next
            Return r
        End Using
    End Function

    Public Overrides Function Test(archive As String, only As IReadOnlyList(Of String), password As String, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Using a = Open(archive, password)
            Dim which = If(only Is Nothing, Nothing, Pick(a, only))
            Return Run(ct, onPercent, Function(j) a.Extract("", j, which))
        End Using
    End Function

    ''' <summary>The files are unpacked to a temporary folder and read there. Remembered for as long as the archive stays the same.</summary>
    Public Overrides Sub FillSums(arc As ArchiveInfo, entries As IReadOnlyList(Of Entry), password As String, ct As CancellationToken, onPercent As Action(Of Integer))
        Dim key = Function(e As Entry) arc.FilePath & "|" & arc.Stamp & "|" & e.Rel
        For Each e In entries
            Dim known As UInteger
            If _sums.TryGetValue(key(e), known) Then e.Crc = known
        Next
        Dim todo = entries.Where(Function(e) Not e.Crc.HasValue AndAlso Paths.IsSafe(e.Rel)).ToList()
        If todo.Count = 0 Then Return
        Dim tmp = Path.Combine(Path.GetTempPath(), Paths.TempMark & Guid.NewGuid().ToString("N").Substring(0, 8))
        Engine.NeedSpace(Path.GetTempPath(), todo.Sum(Function(e) e.Size))
        Try
            Directory.CreateDirectory(tmp)
            Dim r = Extract(arc.FilePath, todo.Select(Function(e) e.Rel).ToList(), tmp, password, ct, onPercent)
            If r.Failed Then Throw New SyncException(T("Δεν διαβάστηκαν τα περιεχόμενα του ¤", "The contents of the ¤ could not be read") & Explain(r))
            For Each e In todo
                ct.ThrowIfCancellationRequested()
                Dim f = Paths.Under(tmp, e.Rel)
                If Not File.Exists(f) OrElse New FileInfo(f).Length <> e.Size Then Continue For
                Dim h As New Crc32()
                Using fs = File.OpenRead(f) : h.Append(fs) : End Using
                e.Crc = h.GetCurrentHashAsUInt32() : _sums(key(e)) = e.Crc.Value
                File.Delete(f)
            Next
        Finally
            Try
                If Directory.Exists(tmp) Then Directory.Delete(tmp, True)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            End Try
        End Try
    End Sub
End Class
