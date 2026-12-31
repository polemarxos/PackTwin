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

    <JsonIgnore> Public Property Status As JobStatus
    <JsonIgnore> Public Property Message As String = ""
    <JsonIgnore> Public Property Result As CompareResult
    <JsonIgnore> Public Property Plan As New PlanCount

    <JsonIgnore> Public ReadOnly Property Dir As Direction
        Get
            Return If(ToArchive, Direction.FolderToRar, Direction.RarToFolder)
        End Get
    End Property

    ''' <summary>Something about the line has changed, so what was found before no longer counts.</summary>
    Public Sub Reset()
        Status = JobStatus.Fresh : Message = "" : Result = Nothing : Plan = New PlanCount
    End Sub

    ''' <summary>What is wrong with the two paths, or "".</summary>
    Public Function Problem() As String
        If Folder = "" Then Return T("Διάλεξε φάκελο", "Choose a folder")
        If Archive = "" Then Return T("Διάλεξε συμπιεσμένο αρχείο", "Choose an archive")
        If Not Path.IsPathFullyQualified(Folder) OrElse Not Path.IsPathFullyQualified(Archive) Then Return T("Χρειάζεται ολόκληρη η διαδρομή", "The full path is needed")
        If Not Directory.Exists(Folder) Then Return T("Ο φάκελος δεν υπάρχει", "The folder does not exist")
        If Directory.Exists(Archive) Then Return T("Χρειάζεται αρχείο, όχι φάκελος", "An archive is needed, not a folder")
        If Not File.Exists(Archive) Then
            If Not ArchiveTool.KindByName(Archive).HasValue Then Return T("Το όνομα πρέπει να τελειώνει σε .rar, .zip ή .7z", "The name must end in .rar, .zip or .7z")
            If Not ToArchive Then Return T("Το συμπιεσμένο αρχείο δεν υπάρχει", "The archive does not exist")
        End If
        Return ""
    End Function

    Private Shared ReadOnly Endings As String() = {".rar", ".zip", ".7z"}

    ''' <summary>D:\Photos.zip goes with D:\Photos, if there is one.</summary>
    Public Shared Function FromArchive(archive As String) As Job
        archive = Engine.FirstVolume(archive)
        Dim name = System.Text.RegularExpressions.Regex.Replace(Path.GetFileName(archive), "(\.part\d+)?\.(rar|zip|7z|cbr|cbz|cb7)(\.\d{3})?$", "", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
        Dim folder = Path.Combine(If(Path.GetDirectoryName(archive), ""), name)
        Return New Job With {.Archive = archive, .Folder = If(Directory.Exists(folder), folder, "")}
    End Function

    ''' <summary>D:\Photos goes with D:\Photos.rar, .zip or .7z next to it; if there is none, a new ZIP.</summary>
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
    Public ReadOnly Property Any As Boolean
        Get
            Return Adds + Replaces + Deletes + Folders > 0
        End Get
    End Property

    Public Shared Function Sum(all As IEnumerable(Of PlanCount)) As PlanCount
        Dim s As New PlanCount
        For Each p In all
            s.Adds += p.Adds : s.Replaces += p.Replaces : s.Deletes += p.Deletes : s.Older += p.Older
            s.Folders += p.Folders : s.Bytes += p.Bytes : s.Seconds += p.Seconds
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
    Public Property TestAfter As Boolean = True
    Public Property CheckContents As Boolean
    ''' <summary>Chosen compression for an archive, 0-5, or -1 for "like the archive".</summary>
    Public Property LevelOf As Func(Of Job, Integer) = Function(j) -1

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
        j.Status = JobStatus.Failed : j.Message = why : j.Result = Nothing : j.Plan = New PlanCount
    End Sub

    Private Sub Look(j As Job, ct As CancellationToken, report As Action(Of ProgressInfo))
        Dim r = _engine.Compare(j.Folder, j.Archive, PasswordOf(j), Nothing, CheckContents, ct, report)
        ' Encrypted files with readable names: ask now, not in the middle of the work.
        If r.Archive.AnyEncrypted AndAlso PasswordOf(j) = "" AndAlso Engine.Chosen(r, j.Dir, j.DeleteExtra).Count > 0 Then Throw New PasswordNeededException(False)
        Dim plan = Engine.Chosen(r, j.Dir, j.DeleteExtra), c As New PlanCount
        For Each p In plan
            If p.Item.IsDir Then c.Folders += 1 : Continue For
            Select Case p.What
                Case Act.Add : c.Adds += 1
                Case Act.Replace : c.Replaces += 1
                Case Act.Delete : c.Deletes += 1
            End Select
            If p.What = Act.Replace AndAlso p.Item.OverwritesNewer(j.Dir) Then c.Older += 1
            If p.What <> Act.Delete Then c.Bytes += If(j.ToArchive, p.Item.InFolder, p.Item.InRar).Size
        Next
        If j.ToArchive AndAlso c.Any AndAlso r.Archive.ReadOnlyReason <> "" Then Throw New SyncException(r.Archive.ReadOnlyReason)
        If c.Any Then c.Seconds = _engine.Forecast(r, j.Dir, j.DeleteExtra, TestAfter, LevelOf(j)).Seconds
        j.Result = r : j.Plan = c
        j.Status = If(c.Any, JobStatus.Todo, JobStatus.Same)
        j.Message = If(c.Any, c.Text(), If(r.Items.All(Function(i) i.State = ItemState.Same), T("Ίδια", "Same"), T("Τίποτα να γίνει προς αυτή την πλευρά", "Nothing to do in this direction")))
    End Sub

    Public Sub Compare(jobs As IReadOnlyList(Of Job), ct As CancellationToken, report As Action(Of ProgressInfo), changed As Action(Of Job))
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

    ''' <summary>Does the lines that were compared and have something to do.</summary>
    Public Sub Sync(jobs As IReadOnlyList(Of Job), ct As CancellationToken, report As Action(Of ProgressInfo), changed As Action(Of Job))
        Dim todo = jobs.Where(Function(j) j.Status = JobStatus.Todo).ToList()
        Dim expected = todo.Select(Function(j) Math.Max(0.1, j.Plan.Seconds)).ToList(), whole = expected.Sum(), done = 0.0
        For n = 0 To todo.Count - 1
            ct.ThrowIfCancellationRequested()
            Dim j = todo(n), at = n, agreed = j.Plan, later = expected.Skip(n + 1).Sum(), before = done
            Lang.ArchiveName = ArchiveTool.KindName(ArchiveTool.KindByName(j.Archive))
            Dim tell = Sub(p As ProgressInfo) report(New ProgressInfo With {.Text = Title(at, todo) & p.Text,
                .Percent = 100 * (before + expected(at) * Math.Max(0, p.Percent) / 100) / whole, .SecondsLeft = If(p.SecondsLeft < 0, -1, p.SecondsLeft + later)})
            Dim rep As SyncReport = Nothing
            If Guarded(j, Sub()
                              ' Looks again: an earlier line may have changed the same folder or archive.
                              Look(j, ct, tell)
                              If j.Plan.Deletes > agreed.Deletes OrElse j.Plan.Older > agreed.Older Then
                                  Throw New SyncException(T("Άλλαξε στο μεταξύ και θα χάνονταν περισσότερα αρχεία από όσα συμφώνησες. Δεν πείραξα τίποτα, κάνε ξανά σύγκριση.",
                                                            "It has changed meanwhile and more files would be lost than you agreed to. Nothing was touched, compare again."))
                              End If
                              If j.Status = JobStatus.Todo Then rep = _engine.Sync(j.Result, j.Dir, j.DeleteExtra, PasswordOf(j), TestAfter, ct, tell, LevelOf(j))
                          End Sub) AndAlso rep IsNot Nothing Then
                j.Result = Nothing : j.Plan = New PlanCount
                j.Status = If(rep.Problems.Count = 0, JobStatus.Done, JobStatus.Partly)
                j.Message = If(rep.Problems.Count = 0, T("Έγινε", "Done"), T("Δεν έγιναν όλα: ", "Not everything was done: ") & rep.Problems(0) & If(rep.Problems.Count > 1, " (+" & rep.Problems.Count - 1 & ")", ""))
            End If
            done += expected(n)
            changed(j)
        Next
    End Sub
End Class
