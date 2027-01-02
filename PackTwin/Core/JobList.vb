Imports System.IO
Imports System.Text.Json.Serialization
Imports System.Threading

Public Enum JobStatus
    Fresh
    Same
    Todo
    Done
    Partly
    Failed
End Enum

''' <summary>One line of the list: a folder and its archive.</summary>
Public Class Job
    Public Property Folder As String = ""
    Public Property Archive As String = ""
    Public Property ToArchive As Boolean = True
    Public Property DeleteExtra As Boolean
    Public Property Checked As Boolean = True
    ''' <summary>Compression of new files, 0-5, or -1 for "like the archive".</summary>
    Public Property Level As Integer = -1
    ''' <summary>Folder inside the archive that matches the folder; "" = the top, Nothing = find it.</summary>
    Public Property Place As String = Nothing

    <JsonIgnore> Public Property Status As JobStatus
    <JsonIgnore> Public Property Message As String = ""
    <JsonIgnore> Public Property Result As CompareResult
    <JsonIgnore> Public Property Plan As New PlanCount
    <JsonIgnore> Public Property LastReport As SyncReport
    ''' <summary>Result of the last test that went well, or "". A failed one is an error of the line.</summary>
    <JsonIgnore> Public Property Tested As String = ""
    ''' <summary>Files the user has unticked since the comparison.</summary>
    <JsonIgnore> Public Property Unticked As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)

    <JsonIgnore> Public ReadOnly Property Dir As Direction
        Get
            Return If(ToArchive, Direction.FolderToRar, Direction.RarToFolder)
        End Get
    End Property

    ''' <summary>Something about the line has changed, so what was found before no longer counts.</summary>
    Public Sub Reset()
        Status = JobStatus.Fresh : Message = "" : Result = Nothing : Plan = New PlanCount : Tested = "" : Unticked.Clear()
    End Sub

    ''' <summary>What is wrong with the two paths, or "".</summary>
    Public Function Problem() As String
        If Folder = "" Then Return T("Διάλεξε φάκελο", "Choose a folder")
        If Archive = "" Then Return T("Διάλεξε συμπιεσμένο αρχείο", "Choose an archive")
        If Not Path.IsPathFullyQualified(Folder) OrElse Not Path.IsPathFullyQualified(Archive) Then Return T("Χρειάζεται ολόκληρη η διαδρομή", "The full path is needed")
        If Not Directory.Exists(Folder) Then Return T("Ο φάκελος δεν υπάρχει", "The folder does not exist")
        If Directory.Exists(Archive) Then Return T("Χρειάζεται αρχείο, όχι φάκελος", "An archive is needed, not a folder")
        If Not File.Exists(Archive) Then
            If Not ArchiveTool.KindByName(Archive).HasValue Then Return T("Το όνομα πρέπει να τελειώνει σε .rar, .zip, .7z ή .omni", "The name must end in .rar, .zip, .7z or .omni")
            If Not ToArchive Then Return T("Το συμπιεσμένο αρχείο δεν υπάρχει", "The archive does not exist")
        End If
        Return ""
    End Function

    Private Shared ReadOnly Endings As String() = {".rar", ".zip", ".7z", ".omni"}

    ''' <summary>D:\Photos.zip goes with D:\Photos, if there is one.</summary>
    Public Shared Function FromArchive(archive As String) As Job
        archive = Engine.FirstVolume(archive)
        Dim name = System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(archive), "(\.part\d+)?\.(rar|zip|7z|omni|cbr|cbz|cb7)(\.\d{3})?$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
        Dim folder = Path.Combine(If(Path.GetDirectoryName(archive), ""), name)
        Return New Job With {.Archive = archive, .Folder = If(Directory.Exists(folder), folder, "")}
    End Function

    ''' <summary>D:\Photos goes with D:\Photos.rar, .zip, .7z or .omni next to it; if there is none, a new ZIP.</summary>
    Public Shared Function FromFolder(folder As String) As Job
        folder = Path.TrimEndingDirectorySeparator(folder)
        If Path.GetFileName(folder) = "" Then Return New Job With {.Folder = folder} ' a whole drive has no name
        Return New Job With {.Folder = folder, .Archive = If(Endings.Select(Function(x) folder & x).FirstOrDefault(Function(x) File.Exists(x)), folder & ".zip")}
    End Function
End Class

Public Class PlanCount
    Public Property Adds As Integer
    Public Property Replaces As Integer
    Public Property Deletes As Integer
    ''' <summary>Newer files that would be replaced by older ones.</summary>
    Public Property Older As Integer
    Public Property Folders As Integer
    Public Property Bytes As Long
    Public Property Seconds As Double
    ''' <summary>This computer has not done such a job yet, so the seconds are a rough guess.</summary>
    Public Property Rough As Boolean
    Public ReadOnly Property Any As Boolean
        Get
            Return Adds + Replaces + Deletes + Folders > 0
        End Get
    End Property

    Public Shared Function Sum(all As IEnumerable(Of PlanCount)) As PlanCount
        Dim s As New PlanCount
        For Each p In all
            s.Adds += p.Adds : s.Replaces += p.Replaces : s.Deletes += p.Deletes : s.Older += p.Older
            s.Folders += p.Folders : s.Bytes += p.Bytes : s.Seconds += p.Seconds : s.Rough = s.Rough OrElse p.Rough
        Next
        Return s
    End Function

    Public Function Text() As String
        Dim bits As New List(Of String)
        If Adds > 0 Then bits.Add(T("νέα: ", "new: ") & Adds)
        If Replaces > 0 Then bits.Add(T("αντικαταστάσεις: ", "replacements: ") & Replaces)
        If Deletes > 0 Then bits.Add(T("διαγραφές: ", "deletions: ") & Deletes)
        If Folders > 0 Then bits.Add(T("φάκελοι: ", "folders: ") & Folders)
        Return String.Join(", ", bits) & If(Bytes > 0, "  (" & Fmt.Size(Bytes) & ")", "")
    End Function
End Class

''' <summary>Goes through the list, one line after the other. A line that fails does not stop the rest.</summary>
Public Class JobRunner
    Private ReadOnly _engine As Engine
    Private ReadOnly _passwords As New Dictionary(Of String, String)(StringComparer.OrdinalIgnoreCase)
    Private ReadOnly _ask As Func(Of Job, Boolean, String)
    Public Property TestAll As Boolean
    Public Property CheckContents As Boolean
    ''' <param name="ask">Asks for a password (job, the last one was wrong). "" = skip this line.</param>
    Public Sub New(engine As Engine, ask As Func(Of Job, Boolean, String))
        _engine = engine
        _ask = ask
    End Sub

    Private Function PasswordOf(j As Job) As String
        Dim p = ""
        Return If(_passwords.TryGetValue(j.Archive, p), p, "")
    End Function

    ''' <summary>Runs work and asks for the password as often as needed. False = skipped or failed, with the reason in the line.</summary>
    Private Function Guarded(j As Job, work As Action) As Boolean
        Try
            Do
                Try
                    work()
                    Return True
                Catch ex As PasswordNeededException
                    Dim p = _ask(j, ex.WasWrong)
                    If p = "" Then Fail(j, T("Παραλείφθηκε, θέλει κωδικό", "Skipped, it needs a password")) : Return False
                    _passwords(j.Archive) = p
                End Try
            Loop
        Catch ex As Exception When TypeOf ex Is SyncException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException OrElse TypeOf ex Is System.ComponentModel.Win32Exception
            Fail(j, ex.Message)
            Return False
        End Try
    End Function

    Private Shared Sub Fail(j As Job, why As String)
        j.Status = JobStatus.Failed : j.Message = why : j.Tested = "" : j.Result = Nothing : j.Plan = New PlanCount
    End Sub

    ''' <summary>Counts what is ticked in a compared line and writes its status. Needed again when a file is ticked or unticked.</summary>
    Public Sub Recount(j As Job)
        Dim c As New PlanCount, r = j.Result
        For Each p In Engine.Chosen(r, j.Dir, j.DeleteExtra)
            If p.Item.IsDir Then c.Folders += 1 : Continue For
            Select Case p.What
                Case Act.Add : c.Adds += 1
                Case Act.Replace : c.Replaces += 1
                Case Act.Delete : c.Deletes += 1
            End Select
            If p.What = Act.Replace AndAlso p.Item.OverwritesNewer(j.Dir) Then c.Older += 1
            If p.What <> Act.Delete Then c.Bytes += If(j.ToArchive, p.Item.InFolder, p.Item.InRar).Size
        Next
        If c.Any Then
            Dim f = _engine.Forecast(r, j.Dir, j.DeleteExtra, TestAll, j.Level)
            c.Seconds = f.Seconds : c.Rough = f.Rough
        End If
        j.Plan = c
        j.Status = If(c.Any, JobStatus.Todo, JobStatus.Same)
        If c.Any Then
            j.Message = c.Text()
        ElseIf r.Items.All(Function(i) i.State = ItemState.Same) Then
            j.Message = T("Ίδια", "Same")
        ElseIf r.Items.Any(Function(i) Not i.Checked AndAlso i.ActionFor(j.Dir, j.DeleteExtra) <> Act.None) Then
            j.Message = T("Δεν έχεις τσεκάρει κάτι", "Nothing is ticked")
        Else
            j.Message = T("Τίποτα να γίνει προς αυτή την πλευρά", "Nothing to do in this direction")
        End If
        If r.Unreadable.Count > 0 Then j.Message &= T(". Δεν διαβάστηκαν: ", ". Could not be read: ") & r.Unreadable.Count
        If r.SkippedLinks > 0 Then j.Message &= T(". Σύνδεσμοι που παραλείπονται: ", ". Links left out: ") & r.SkippedLinks
    End Sub

    Private Sub Look(j As Job, ct As CancellationToken, report As Action(Of ProgressInfo))
        Dim r = _engine.Compare(j.Folder, j.Archive, PasswordOf(j), j.Place, CheckContents, ct, report)
        ' Encrypted files with readable names: ask now, not in the middle of the work.
        If r.Archive.AnyEncrypted AndAlso PasswordOf(j) = "" AndAlso Engine.Chosen(r, j.Dir, j.DeleteExtra).Count > 0 Then Throw New PasswordNeededException(False)
        If j.ToArchive AndAlso r.Archive.ReadOnlyReason <> "" AndAlso Engine.Chosen(r, j.Dir, j.DeleteExtra).Count > 0 Then Throw New SyncException(r.Archive.ReadOnlyReason)
        j.Result = r
        Recount(j)
    End Sub

    Public Sub Compare(jobs As IReadOnlyList(Of Job), ct As CancellationToken, report As Action(Of ProgressInfo), changed As Action(Of Job))
        _engine.ForgetSums()
        For n = 0 To jobs.Count - 1
            ct.ThrowIfCancellationRequested()
            Dim j = jobs(n), at = n
            j.Reset()
            Dim wrong = j.Problem()
            If wrong <> "" Then Fail(j, wrong) : changed(j) : Continue For
            Lang.ArchiveName = ArchiveTool.KindName(ArchiveTool.KindByName(j.Archive))
            Guarded(j, Sub() Look(j, ct, Sub(p) report(New ProgressInfo With {.Text = Title(at, jobs) & p.Text,
                .Percent = 100.0 * (at + Math.Max(0, p.Percent) / 100) / jobs.Count})))
            changed(j)
        Next
    End Sub

    Private Shared Function Title(n As Integer, jobs As IReadOnlyList(Of Job)) As String
        Return $"{n + 1}/{jobs.Count}  {Path.GetFileName(jobs(n).Archive)}:  "
    End Function

    ''' <summary>What the user saw and left ticked: the file, what happens to it, and whether an older one replaces a newer one.</summary>
    Private Shared Function Agreed(j As Job) As HashSet(Of String)
        Return New HashSet(Of String)(Engine.Chosen(j.Result, j.Dir, j.DeleteExtra).Select(Function(p) Mark(p.Item, p.What, j)), StringComparer.OrdinalIgnoreCase)
    End Function
    Private Shared Function Mark(i As CompareItem, what As Act, j As Job) As String
        Return what.ToString() & If(i.OverwritesNewer(j.Dir), "!", "") & "|" & i.Rel
    End Function

    ''' <summary>Does the lines that were compared and have something to do. Only changes that were shown are made.</summary>
    Public Sub Sync(jobs As IReadOnlyList(Of Job), ct As CancellationToken, report As Action(Of ProgressInfo), changed As Action(Of Job))
        Dim todo = jobs.Where(Function(j) j.Status = JobStatus.Todo AndAlso j.Result IsNot Nothing).ToList()
        Dim expected = todo.Select(Function(j) Math.Max(0.1, j.Plan.Seconds)).ToList(), done = 0.0, top = 0.0
        For n = 0 To todo.Count - 1
            ct.ThrowIfCancellationRequested()
            Dim j = todo(n), at = n, seen = Agreed(j), before = done, unseen = 0, clock = Diagnostics.Stopwatch.StartNew()
            ' The lines before have shown how fast this computer is.
            For k = n To todo.Count - 1
                If n > 0 Then expected(k) = Math.Max(0.1, _engine.Forecast(todo(k).Result, todo(k).Dir, todo(k).DeleteExtra, TestAll, todo(k).Level).Seconds)
            Next
            Dim later = expected.Skip(n + 1).Sum()
            Lang.ArchiveName = ArchiveTool.KindName(ArchiveTool.KindByName(j.Archive))
            Dim tell = Sub(p As ProgressInfo)
                           Dim left = If(p.SecondsLeft < 0, expected(at), p.SecondsLeft) + later, spent = before + clock.Elapsed.TotalSeconds
                           top = Math.Min(99.9, Math.Max(top, 100 * spent / (spent + left + 0.01))) ' never goes back
                           report(New ProgressInfo With {.Text = Title(at, todo) & p.Text, .Percent = top, .SecondsLeft = left})
                       End Sub
            Dim rep As SyncReport = Nothing
            j.Tested = "" ' was about the file before this
            If Guarded(j, Sub()
                              ' Looks again: an earlier line, or the user, may have changed the same folder or archive meanwhile.
                              Look(j, ct, tell)
                              Dim was = If(j.Unticked, New HashSet(Of String))
                              unseen = 0
                              For Each i In j.Result.Items
                                  Dim what = i.ActionFor(j.Dir, j.DeleteExtra)
                                  If what = Act.None OrElse seen.Contains(Mark(i, what, j)) Then Continue For
                                  i.Checked = False
                                  If Not was.Contains(i.Rel) Then unseen += 1
                              Next
                              Recount(j)
                              If j.Status = JobStatus.Todo Then rep = _engine.Sync(j.Result, j.Dir, j.DeleteExtra, PasswordOf(j), TestAll, ct, tell, j.Level)
                          End Sub) Then
                Dim more = If(unseen > 0, T(" Στο μεταξύ προέκυψαν κι άλλες αλλαγές, που δεν έγιναν. Κάνε ξανά σύγκριση.", " Other changes have come up meanwhile and were not made. Compare again."), "")
                j.LastReport = If(rep, New SyncReport())
                If j.LastReport.Problems.Count > 0 Then
                    j.Status = JobStatus.Partly
                    j.Message = T("Δεν έγιναν όλα: ", "Not everything was done: ") & rep.Problems(0) & If(rep.Problems.Count > 1, " (+" & rep.Problems.Count - 1 & ")", "") & more
                Else
                    j.Status = If(more = "", JobStatus.Done, JobStatus.Partly)
                    j.Message = If(rep Is Nothing, T("Δεν χρειάστηκε κάτι.", "Nothing was needed."), T("Έγινε: ", "Done: ") & j.Plan.Text()) & more
                End If
                j.Result = Nothing : j.Plan = New PlanCount
            End If
            done += clock.Elapsed.TotalSeconds
            changed(j)
        Next
    End Sub

    ''' <summary>Tests the archives themselves. What was compared stays as it is, unless an archive turns out to be damaged.</summary>
    Public Sub Test(jobs As IReadOnlyList(Of Job), ct As CancellationToken, report As Action(Of ProgressInfo), changed As Action(Of Job))
        Dim sizes = jobs.Select(Function(j) CDbl(Math.Max(1, If(File.Exists(j.Archive), New FileInfo(j.Archive).Length, 1)))).ToList(), whole = sizes.Sum(), done = 0.0, clock = Diagnostics.Stopwatch.StartNew()
        For n = 0 To jobs.Count - 1
            ct.ThrowIfCancellationRequested()
            Dim j = jobs(n), at = n, before = done, files = 0, size = sizes(n)
            j.Tested = ""
            If Guarded(j, Sub() files = _engine.TestArchive(j.Archive, PasswordOf(j), ct, Sub(p) report(New ProgressInfo With {.Text = Title(at, jobs) & p.Text,
                    .Percent = 100 * (before + sizes(at) * Math.Max(0, p.Percent) / 100) / whole, .SecondsLeft = If(p.SecondsLeft < 0, -1, p.SecondsLeft + (clock.Elapsed.TotalSeconds + p.SecondsLeft) / (before + size) * (whole - before - size))}))) Then
                j.Tested = T("Δοκιμή εντάξει", "Test OK") & " (" & files & ")"
            End If
            done += sizes(n)
            changed(j)
        Next
    End Sub

    ''' <summary>Packs the whole archive of a line again. False = it failed, with the reason in the line.</summary>
    Public Function Recompress(j As Job, level As Integer, ct As CancellationToken, report As Action(Of ProgressInfo)) As Boolean
        Dim out As (OldSize As Long, NewSize As Long, Problems As List(Of String)) = Nothing, arc = j.Result.Archive
        Lang.ArchiveName = ArchiveTool.KindName(arc.Kind)
        If Not Guarded(j, Sub() out = _engine.Recompress(arc, level, PasswordOf(j), ct, report)) Then Return False
        j.Reset()
        j.Level = level ' new files should follow the same level
        j.Status = If(out.Problems.Count = 0, JobStatus.Done, JobStatus.Partly)
        j.Message = T("Έγινε. Μέγεθος πριν: ", "Done. Size before: ") & Fmt.Size(out.OldSize) & T(", τώρα: ", ", now: ") & Fmt.Size(out.NewSize) & If(out.Problems.Count > 0, ". " & out.Problems(0), "")
        Return True
    End Function
End Class
