Imports System.IO
Imports System.Threading
Imports Xunit

' One at a time, like the app: a Rar.exe started by another test would inherit the files the .omni engine has open and keep them locked.
<Assembly: CollectionBehavior(DisableTestParallelization:=True)>

''' <summary>Real runs with a real rar. RAR_EXE says which one (default: /usr/bin/rar).</summary>
Public MustInherit Class SyncTests
    Implements IDisposable
    Protected ReadOnly Kind As ArchiveKind
    Protected ReadOnly _raw As RarTool, _seven As String
    Protected ReadOnly _root As String = Path.Combine(Path.GetTempPath(), "rt-" & Guid.NewGuid().ToString("N"))
    Protected ReadOnly _f As String, _a As String, _bin As New List(Of String), _tool As ArchiveTool, _e As Engine

    Protected Sub New(k As ArchiveKind)
        Kind = k
        _f = Path.Combine(_root, "Φωτογραφίες") : _a = Path.Combine(_root, "test" & ArchiveTool.EndingOf(k))
        Directory.CreateDirectory(_f)
        Dim exe = If(Environment.GetEnvironmentVariable("RAR_EXE"), "/usr/bin/rar")
        _raw = New RarTool(exe, If(Environment.GetEnvironmentVariable("RAR_LISTER"), exe))
        _seven = If(Environment.GetEnvironmentVariable("SEVEN_EXE"), "/usr/bin/7zz")
        _tool = If(k = ArchiveKind.Rar, DirectCast(_raw, ArchiveTool), If(k = ArchiveKind.Omni, DirectCast(New OmniTool(Environment.GetEnvironmentVariable("OMNI_ENGINE")), ArchiveTool), New SevenTool(_seven)))
        _e = New Engine(Function(any) _tool, Sub(l)
                                   For Each x In l
                                       _bin.Add(Path.GetFileName(x)) : File.SetAttributes(x, FileAttributes.Normal) : File.Delete(x)
                                   Next
                               End Sub, New SpeedBook(New Dictionary(Of String, Double())))
    End Sub
    Public Sub Dispose() Implements IDisposable.Dispose
        For k = 1 To 20
            Try
                Directory.Delete(_root, True) : Return
            Catch ex As IOException
                Thread.Sleep(200)
            End Try
        Next
    End Sub

    Protected Sub Put(rel As String, text As String, Optional minutes As Integer = 0)
        Dim p = Paths.Under(_f, rel)
        Directory.CreateDirectory(Path.GetDirectoryName(p))
        File.WriteAllText(p, text)
        File.SetLastWriteTimeUtc(p, New Date(2026, 7, 1, 10, 0, 0, DateTimeKind.Utc).AddMinutes(minutes))
    End Sub
    Protected Function Cmp(Optional pw As String = "", Optional prefix As String = Nothing, Optional deep As Boolean = False) As CompareResult
        Return _e.Compare(_f, _a, pw, prefix, deep, CancellationToken.None, Sub(p) Return)
    End Function
    Protected Function Go(d As Direction, del As Boolean, Optional pw As String = "") As SyncReport
        Return _e.Sync(Cmp(pw), d, del, pw, True, CancellationToken.None, Sub(p) Return)
    End Function
    Protected Function RarCmd(dir As String, ParamArray args As String()) As Integer
        If Kind = ArchiveKind.Rar Then Return _raw.Run(_raw.Exe, dir, args, "", CancellationToken.None).Code
        If Kind = ArchiveKind.Omni Then
            Dim pw = If(args.FirstOrDefault(Function(x) x.StartsWith("-p") OrElse x.StartsWith("-hp")), ""), plain = args.Skip(1).Where(Function(x) Not x.StartsWith("-")).ToList()
            pw = If(pw.StartsWith("-hp"), pw.Substring(3), If(pw = "", "", pw.Substring(2)))
            If args(0) = "t" Then Return _tool.Test(plain(0), Nothing, pw, CancellationToken.None, Nothing).Code
            Dim names = plain.Skip(1).SelectMany(Function(x) If(Directory.Exists(Path.Combine(dir, x)), Directory.GetFileSystemEntries(Path.Combine(dir, x), "*", SearchOption.AllDirectories), {Path.Combine(dir, x)})).
                Select(Function(x) Path.GetRelativePath(dir, x).Replace("/"c, "\"c)).ToList()
            Return _tool.Add(plain(0), dir, names, "", pw, New Packing With {.Level = 2}, CancellationToken.None, Nothing).Code
        End If
        ' The same command in 7-Zip's words.
        Dim a = args.Where(Function(x) x <> "-idq" AndAlso x <> "-r").Select(Function(x) If(x.StartsWith("-hp"), "-p" & x.Substring(3), x)).ToList()
        If args.Any(Function(x) x.StartsWith("-hp")) Then a.Insert(1, "-mhe=on")
        If Kind = ArchiveKind.Zip AndAlso args(0) = "a" Then a.Insert(1, "-mcu=on")
        Dim psi As New Diagnostics.ProcessStartInfo(_seven) With {.WorkingDirectory = dir, .RedirectStandardOutput = True, .RedirectStandardInput = True}
        For Each x In a : psi.ArgumentList.Add(x) : Next
        Using p = Diagnostics.Process.Start(psi)
            p.StandardInput.Close() : p.StandardOutput.ReadToEnd() : p.WaitForExit()
            Return p.ExitCode
        End Using
    End Function
    Protected Function StateOf(r As CompareResult, rel As String) As ItemState
        Return r.Items.Single(Function(i) i.Rel = rel).State
    End Function
    Protected Sub AllSame(Optional pw As String = "")
        Assert.All(Cmp(pw, deep:=True).Items, Sub(i) Assert.Equal(ItemState.Same, i.State))
        Assert.Empty(Directory.GetFileSystemEntries(_root, "~packtwin-*", SearchOption.AllDirectories))
    End Sub

    <Fact> Public Sub NewArchive_ThenEverythingIsSame()
        Put("a.txt", "1") : Put("sub\a.txt", "2") : Put("sub\βαθιά\ένα αρχείο.txt", "3") : Put("-x.txt", "4") : Put("@x.txt", "5") : Put("s\[a] 100% & b.txt", "6")
        Directory.CreateDirectory(Path.Combine(_f, "άδειος"))
        Dim r = Go(Direction.FolderToRar, False)
        Assert.Empty(r.Problems) : Assert.Equal(6, r.Added)
        AllSame()
        Assert.Contains(Cmp().Items, Function(i) i.Rel = "άδειος" AndAlso i.IsDir)
    End Sub

    <Fact> Public Sub FolderToRar_AddsReplacesDeletes_OnlyExactNames()
        Put("a.txt", "1") : Put("sub\a.txt", "2") : Put("sub\keep.txt", "k") : Put("old\x.txt", "x") : Put("old\y\z.txt", "z")
        Go(Direction.FolderToRar, False)
        File.Delete(Path.Combine(_f, "a.txt")) : Directory.Delete(Path.Combine(_f, "old"), True)
        Put("sub\a.txt", "22", 5) : Put("new.txt", "n")
        Dim c = Cmp()
        Assert.Equal(ItemState.OnlyRar, StateOf(c, "a.txt")) : Assert.Equal(ItemState.NewerFolder, StateOf(c, "sub\a.txt"))
        Dim r = Go(Direction.FolderToRar, False)
        Assert.Equal(1, r.Added) : Assert.Equal(1, r.Replaced) : Assert.Equal(0, r.Deleted)
        Assert.Equal(ItemState.OnlyRar, StateOf(Cmp(), "a.txt"))
        r = Go(Direction.FolderToRar, True)
        Assert.Equal(3, r.Deleted) : Assert.Empty(r.Problems)
        AllSame()
        Assert.Equal(3, Cmp().Items.Where(Function(i) Not i.IsDir).Count())
        Assert.All(_bin, Sub(b) Assert.EndsWith(Path.GetExtension(_a), b))
    End Sub

    <Fact> Public Sub RarToFolder_AddsReplacesDeletes()
        Put("a.txt", "1") : Put("sub\a.txt", "2") : Put("sub\βαθιά\ω.txt", "3")
        Directory.CreateDirectory(Path.Combine(_f, "άδειος"))
        Go(Direction.FolderToRar, False)
        Directory.Delete(Path.Combine(_f, "sub", "βαθιά"), True) : Directory.Delete(Path.Combine(_f, "άδειος"))
        Put("a.txt", "changed", 9) : Put("extra\e.txt", "e")
        Dim c = Cmp()
        Assert.True(c.Items.Single(Function(i) i.Rel = "a.txt").OverwritesNewer(Direction.RarToFolder))
        Dim r = Go(Direction.RarToFolder, True)
        Assert.Empty(r.Problems) : Assert.Equal((1, 1, 1), (r.Added, r.Replaced, r.Deleted))
        Assert.Equal("1", File.ReadAllText(Path.Combine(_f, "a.txt")))
        Assert.False(Directory.Exists(Path.Combine(_f, "extra"))) : Assert.True(Directory.Exists(Path.Combine(_f, "άδειος")))
        Assert.Equal({"a.txt", "e.txt"}, _bin.Where(Function(b) b.EndsWith(".txt")).OrderBy(Function(b) b))
        AllSame()
    End Sub

    <Fact> Public Sub Unticked_StayUntouched_AndTheirFolderToo()
        Put("old\x.txt", "x") : Put("old\y.txt", "y") : Put("a.txt", "a")
        Go(Direction.FolderToRar, False)
        Directory.Delete(Path.Combine(_f, "old"), True)
        Dim c = Cmp()
        c.Items.Single(Function(i) i.Rel = "old\x.txt").Checked = False
        Dim r = _e.Sync(c, Direction.FolderToRar, True, "", True, CancellationToken.None, Sub(p) Return)
        Assert.Equal(1, r.Deleted) : Assert.Empty(r.Problems)
        Dim after = Cmp().Items.Select(Function(i) i.Rel).ToList()
        Assert.Contains("old\x.txt", after) : Assert.DoesNotContain("old\y.txt", after)
    End Sub

    <Fact> Public Sub ArchiveMadeFromTheFolderItself_IsMatched()
        Put("a.txt", "1") : Put("sub\b.txt", "2")
        Assert.Equal(0, RarCmd(_root, "a", "-idq", "-r", _a, "Φωτογραφίες"))
        Dim c = Cmp()
        Assert.Equal("Φωτογραφίες", c.Prefix)
        Assert.All(c.Items, Sub(i) Assert.Equal(ItemState.Same, i.State))
        Put("sub\new.txt", "n") : File.Delete(Path.Combine(_f, "a.txt"))
        Dim r = Go(Direction.FolderToRar, True)
        Assert.Equal((1, 1), (r.Added, r.Deleted)) : AllSame()
        Assert.All(Cmp(prefix:="").Archive.Entries, Sub(e) Assert.StartsWith("Φωτογραφίες", e.Rel))
        Directory.Delete(Path.Combine(_f, "sub"), True)
        r = Go(Direction.RarToFolder, True)
        Assert.Equal(2, r.Added) : AllSame()
    End Sub

    <Fact> Public Sub SameContentsOtherDate_IsSame_AndDeepCheckFindsHiddenChange()
        Put("a.txt", "abc") : Put("b.txt", "abc")
        Go(Direction.FolderToRar, False)
        Put("a.txt", "abc", 60) : Put("b.txt", "xyz")
        Dim c = Cmp()
        Assert.Equal(If(Kind = ArchiveKind.Omni, ItemState.NewerFolder, ItemState.Same), StateOf(c, "a.txt")) : Assert.Equal(ItemState.Same, StateOf(c, "b.txt"))
        Assert.Equal(ItemState.Same, StateOf(Cmp(deep:=True), "a.txt"))
        Assert.Equal(ItemState.Differs, StateOf(Cmp(deep:=True), "b.txt"))
    End Sub

    <Theory> <InlineData("-p", "κωδικός 1!")> <InlineData("-hp", "κωδικός 1!")> <InlineData("-hp", "пароль ж 密")> <InlineData("-p", "abc 12!$")> <InlineData("-hp", "x""y")> Public Sub Passwords(sw As String, pw As String)
        If Kind = ArchiveKind.Omni AndAlso sw = "-p" Then Return ' a password always hides the names too
        If Kind = ArchiveKind.Zip AndAlso (sw = "-hp" OrElse pw.Any(Function(ch) AscW(ch) > 126)) Then Return
        If pw.Contains("""") AndAlso (Kind = ArchiveKind.SevenZip OrElse OperatingSystem.IsWindows()) Then Return ' the test's own command line can't carry it
        Put("a.txt", "1")
        Assert.Equal(0, RarCmd(_f, "a", "-idq", sw & pw, _a, "a.txt"))
        If sw = "-hp" Then
            Assert.False(Assert.Throws(Of PasswordNeededException)(Sub() Cmp()).WasWrong)
            Assert.True(Assert.Throws(Of PasswordNeededException)(Sub() Cmp("no")).WasWrong)
        End If
        Put("b.txt", "2") : Put("a.txt", "11", 5)
        Dim r = Go(Direction.FolderToRar, False, pw)
        Assert.Empty(r.Problems) : Assert.Equal((1, 1), (r.Added, r.Replaced))
        Dim c = Cmp(pw)
        Assert.All(c.Archive.Entries, Sub(x) Assert.True(x.Encrypted))
        Assert.Equal(sw = "-hp", c.Archive.HeadersEncrypted)
        File.Delete(Path.Combine(_f, "a.txt")) : File.Delete(Path.Combine(_f, "b.txt"))
        Assert.Throws(Of PasswordNeededException)(Sub() Go(Direction.RarToFolder, False, If(sw = "-hp", "no", "no")))
        Assert.Empty(Directory.GetFileSystemEntries(_f))
        Assert.Equal(2, Go(Direction.RarToFolder, False, pw).Added)
        Assert.Equal("11", File.ReadAllText(Path.Combine(_f, "a.txt")))
        ' The real password still opens it from outside.
        Assert.Equal(0, RarCmd(_f, "t", "-idq", "-p" & pw, _a))
    End Sub

    <Fact> Public Sub WrongPasswordForDataOnly_NeverMixesPasswords()
        Put("a.txt", "1")
        RarCmd(_f, "a", "-idq", "-pgood", _a, "a.txt")
        Put("b.txt", "2")
        Dim before = File.ReadAllBytes(_a)
        Assert.ThrowsAny(Of SyncException)(Sub() Go(Direction.FolderToRar, False, "bad"))
        Assert.Equal(before, File.ReadAllBytes(_a))
    End Sub

    <Fact> Public Sub ArchiveInsideTheFolder_IsNotPacked()
        Put("a.txt", "1")
        Dim inside = Path.Combine(_f, "me" & Path.GetExtension(_a))
        For k = 1 To 2
            Dim c = _e.Compare(_f, inside, "", Nothing, False, CancellationToken.None, Sub(p) Return)
            Assert.Equal({"a.txt"}, c.Items.Select(Function(i) i.Rel))
            _e.Sync(c, Direction.FolderToRar, True, "", True, CancellationToken.None, Sub(p) Return)
        Next
    End Sub

    <Fact> Public Sub FileAgainstFolder_IsConflict_AndLeftAlone()
        Put("x", "file") : Put("a.txt", "1") : Go(Direction.FolderToRar, False)
        File.Delete(Path.Combine(_f, "x")) : Put("x\inner.txt", "i")
        Dim c = Cmp()
        Assert.Equal(ItemState.Conflict, StateOf(c, "x")) : Assert.Equal(ItemState.Conflict, StateOf(c, "x\inner.txt"))
        Go(Direction.FolderToRar, True) : Go(Direction.RarToFolder, True)
        Assert.True(File.Exists(Path.Combine(_f, "x", "inner.txt")))
    End Sub

    <Fact> Public Sub ChangedAfterCompare_IsRefused()
        Put("a.txt", "1") : Go(Direction.FolderToRar, False) : Put("a.txt", "22", 5)
        Dim c = Cmp() : Put("a.txt", "333", 6)
        Assert.Throws(Of SyncException)(Sub() _e.Sync(c, Direction.RarToFolder, False, "", True, CancellationToken.None, Sub(p) Return))
        Assert.Equal("333", File.ReadAllText(Path.Combine(_f, "a.txt")))
    End Sub

    <Fact> Public Sub Emptying_IsRefused_AndCancelLeavesNothing()
        Put("a.txt", "1") : Go(Direction.FolderToRar, False) : File.Delete(Path.Combine(_f, "a.txt"))
        Dim before = File.ReadAllBytes(_a)
        Assert.Throws(Of SyncException)(Sub() Go(Direction.FolderToRar, True))
        Put("b.txt", "2")
        Dim cts As New CancellationTokenSource()
        Assert.ThrowsAny(Of OperationCanceledException)(Sub() _e.Sync(Cmp(), Direction.FolderToRar, True, "", True, cts.Token, Sub(p) cts.Cancel()))
        Assert.Equal(before, File.ReadAllBytes(_a))
        Assert.Empty(Directory.GetFileSystemEntries(_root, "~packtwin-*", SearchOption.AllDirectories))
    End Sub

    <Fact> Public Sub WinterAndSummerTimes()
        Put("w.txt", "1") : Put("s.txt", "2")
        File.SetLastWriteTimeUtc(Path.Combine(_f, "w.txt"), New Date(2026, 1, 15, 1, 2, 3, DateTimeKind.Utc))
        ' 03:30 local happens twice on 25 Oct 2026 in Greece.
        File.SetLastWriteTimeUtc(Path.Combine(_f, "s.txt"), New Date(2026, 10, 25, 0, 30, 0, DateTimeKind.Utc))
        Assert.Empty(Go(Direction.FolderToRar, False).Problems) : AllSame()
    End Sub

    <Fact> Public Sub NotARar_IsRefused()
        File.WriteAllText(_a, "PK hello") : Put("a.txt", "1")
        Assert.IsNotType(Of PasswordNeededException)(Assert.ThrowsAny(Of SyncException)(Sub() Cmp()))
    End Sub

    <Fact> Public Sub ChosenPlaceWithAnotherName()
        Put("x\1.txt", "1") : Put("y\2.txt", "2") : Go(Direction.FolderToRar, False)
        Dim other = Path.Combine(_root, "αλλού") : Directory.CreateDirectory(other)
        File.WriteAllText(Path.Combine(other, "νέο.txt"), "n")
        Dim c = _e.Compare(other, _a, "", "x", False, CancellationToken.None, Sub(p) Return)
        Dim r = _e.Sync(c, Direction.FolderToRar, True, "", True, CancellationToken.None, Sub(p) Return)
        Assert.Empty(r.Problems) : Assert.Equal((1, 1), (r.Added, r.Deleted))
        Assert.Equal({"x\νέο.txt", "y\2.txt"}, Cmp(prefix:="").Archive.Entries.Where(Function(e) Not e.IsDir).Select(Function(e) e.Rel).OrderBy(Function(e) e, StringComparer.Ordinal))
        Assert.True(File.Exists(Path.Combine(other, "νέο.txt")))
    End Sub

    <Fact> Public Sub UntickedNewFile_IsNotBroughtAlongByItsFolder()
        Put("a.txt", "1") : Go(Direction.FolderToRar, False)
        Put("new\yes.txt", "y") : Put("new\no.txt", "n")
        Dim c = Cmp() : c.Items.Single(Function(i) i.Rel = "new\no.txt").Checked = False
        Dim r = _e.Sync(c, Direction.FolderToRar, False, "", True, CancellationToken.None, Sub(p) Return)
        Assert.Empty(r.Problems) : Assert.Equal(1, r.Added)
        Assert.DoesNotContain(Cmp().Archive.Entries, Function(e) e.Rel = "new\no.txt")
    End Sub

    <Fact> Public Sub FolderThatBecomesEmpty_Stays()
        Put("a.txt", "1") : Put("sub\only.txt", "2") : Go(Direction.FolderToRar, False)
        File.Delete(Path.Combine(_f, "sub", "only.txt"))
        Assert.Equal(1, Go(Direction.FolderToRar, True).Deleted) : AllSame()
        _e.Recompress(Cmp().Archive, 5, "", CancellationToken.None, Sub(p) Return) : AllSame()
    End Sub

    <Fact> Public Sub NoCopyIsMade_AndTheOriginalIsNotTouchedUntilTheEnd()
        Put("a.txt", "1") : Put("b.txt", "2") : Go(Direction.FolderToRar, False)
        Dim before = File.ReadAllBytes(_a), stamp = File.GetLastWriteTimeUtc(_a), texts As New List(Of String)
        File.Delete(Path.Combine(_f, "b.txt")) : Put("a.txt", "11", 5) : Put("c.txt", "3")
        Dim same = True
        _e.Sync(Cmp(), Direction.FolderToRar, True, "", True, CancellationToken.None,
                Sub(p)
                    texts.Add(p.Text)
                    If File.GetLastWriteTimeUtc(_a) <> stamp Then same = False
                    Try
                        Using fs As New FileStream(_a, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete), ms As New MemoryStream()
                            fs.CopyTo(ms)
                            If Not ms.ToArray().SequenceEqual(before) Then same = False
                        End Using
                    Catch ex As IOException ' the program has it open just now; the next report looks again
                    End Try
                End Sub, 5)
        Assert.True(same) : AllSame()
        Assert.DoesNotContain(texts, Function(x) x.Contains("αντίγραφο"))
        Assert.Empty(Directory.GetFiles(_root, "__rar_*"))
    End Sub

    <Fact> Public Sub ReadOnlyArchive_IsCopiedInstead()
        Put("a.txt", "1") : Go(Direction.FolderToRar, False)
        File.SetAttributes(_a, FileAttributes.ReadOnly)
        Try
            Dim texts As New List(Of String)
            Put("b.txt", "2")
            _e.Sync(Cmp(), Direction.FolderToRar, False, "", True, CancellationToken.None, Sub(p) texts.Add(p.Text))
            Assert.Contains(texts, Function(x) x.Contains("αντίγραφο")) : AllSame()
        Finally
            For Each f In Directory.GetFiles(_root) : File.SetAttributes(f, FileAttributes.Normal) : Next
        End Try
    End Sub

    <Fact> Public Sub List_DoesEveryLine_AndOneBadLineStopsNothing()
        Put("a\1.txt", "1") : Put("b\2.txt", "2") : Put("c\3.txt", "3")
        Dim make = Function(n As String) New Job With {.Folder = Path.Combine(_f, n), .Archive = Path.Combine(_root, n & Path.GetExtension(_a))}
        Dim jobs = {make("a"), make("b"), make("missing"), make("c")}, seen As New List(Of Double)
        File.WriteAllText(jobs(1).Archive, "broken")
        Dim run As New JobRunner(_e, Function(j, w) "")
        run.Compare(jobs, CancellationToken.None, Sub(p) Return, Sub(j) Return)
        Assert.Equal({JobStatus.Todo, JobStatus.Failed, JobStatus.Failed, JobStatus.Todo}, jobs.Select(Function(j) j.Status))
        run.Sync(jobs, CancellationToken.None, Sub(p) seen.Add(p.Percent), Sub(j) Return)
        Assert.Equal({JobStatus.Done, JobStatus.Failed, JobStatus.Failed, JobStatus.Done}, jobs.Select(Function(j) j.Status))
        Assert.All(seen, Sub(v) Assert.InRange(v, 0, 100))
        run.Compare(jobs, CancellationToken.None, Sub(p) Return, Sub(j) Return)
        Assert.Equal(JobStatus.Same, jobs(0).Status) : Assert.Equal(JobStatus.Same, jobs(3).Status)
        Assert.Equal("broken", File.ReadAllText(jobs(1).Archive))
    End Sub

    <Fact> Public Sub List_MakesOnlyTheChangesThatWereShown()
        Put("a\1.txt", "1") : Put("b\2.txt", "2")
        Dim jobs = {New Job With {.Folder = Path.Combine(_f, "a"), .Archive = _a, .DeleteExtra = True}, New Job With {.Folder = Path.Combine(_f, "b"), .Archive = _a, .DeleteExtra = True}}
        Dim run As New JobRunner(_e, Function(x, w) "")
        run.Compare(jobs, CancellationToken.None, Sub(p) Return, Sub(x) Return)
        Put("a\late.txt", "came after the comparison")
        run.Sync(jobs, CancellationToken.None, Sub(p) Return, Sub(x) Return)
        ' late.txt was not shown, and neither was that the second line would delete the first one's file.
        Assert.Equal({JobStatus.Partly, JobStatus.Partly}, jobs.Select(Function(x) x.Status))
        Assert.Equal({"1.txt", "2.txt"}, _e.Compare(_f, _a, "", "", False, CancellationToken.None, Sub(p) Return).Archive.Entries.Select(Function(x) x.Rel).OrderBy(Function(x) x))
    End Sub

    ''' <summary>A solid archive with a file to replace, one to delete and one to add. Returns what the progress said.</summary>
    Private Function SolidSync(change As Action, Optional del As Boolean = True, Optional pw As String = "") As HashSet(Of String)
        For Each n In {"keep.txt", "old.txt", "sub\more.txt"} : Put(n, "one") : Next
        Put("gone.txt", "x")
        Dim a As New List(Of String) From {"a", "-idq", "-r"}
        If Kind = ArchiveKind.Rar Then a.Add("-s")
        If pw <> "" Then a.Add("-p" & pw)
        a.AddRange({_a, If(Kind = ArchiveKind.Rar, "*", ".")})
        Assert.Equal(0, RarCmd(_f, a.ToArray()))
        File.Delete(Path.Combine(_f, "gone.txt")) : Put("old.txt", "two", 5) : Put("new.txt", "n")
        change()
        Dim said As New HashSet(Of String)
        Dim c = Cmp(pw)
        Assert.Equal(Solid, c.Archive.IsSolid)
        Dim r = _e.Sync(c, Direction.FolderToRar, del, pw, False, CancellationToken.None, Sub(p) said.Add(p.Text))
        Assert.Empty(r.Problems) : Assert.Equal(1, r.Added) : Assert.Equal(1, r.Replaced) : Assert.Equal(If(del, 1, 0), r.Deleted)
        Assert.Single(_bin)
        Return said
    End Function
    Private ReadOnly Property Solid As Boolean
        Get
            Return Kind = ArchiveKind.Rar OrElse Kind = ArchiveKind.SevenZip
        End Get
    End Property
    Private Shared Function StartedAnew(said As HashSet(Of String)) As Boolean
        Return said.Any(Function(t1) t1.StartsWith("Συμπιέζω από την αρχή", StringComparison.Ordinal) OrElse t1.StartsWith("Compressing from the start", StringComparison.Ordinal))
    End Function

    <Fact> Public Sub Solid_IsCompressedOnceNotTwice()
        Dim said = SolidSync(Sub() Return)
        Assert.Equal(Solid, StartedAnew(said))
        Assert.Equal(Solid, Cmp().Archive.IsSolid)
        AllSame()
    End Sub

    <Fact> Public Sub Solid_WithPassword()
        Assert.Equal(Solid, StartedAnew(SolidSync(Sub() Return, pw:="pw1")))
        Assert.All(Cmp("pw1").Archive.Entries.Where(Function(e) Not e.IsDir), Sub(e) Assert.True(e.Encrypted))
        AllSame("pw1")
    End Sub

    <Fact> Public Sub Solid_FileOnlyInTheArchiveIsKept()
        Assert.False(StartedAnew(SolidSync(Sub() Return, del:=False)))
        Assert.Equal(ItemState.OnlyRar, StateOf(Cmp(), "gone.txt"))
    End Sub

    <Fact> Public Sub Solid_SecretlyChangedFileStaysAsItWas()
        SolidSync(Sub() Put("keep.txt", "ONE")) ' same size and date, so the comparison calls it the same
        Assert.Equal(ItemState.Differs, StateOf(Cmp(deep:=True), "keep.txt"))
        Assert.Equal(ItemState.Same, StateOf(Cmp(deep:=True), "old.txt"))
    End Sub

    <Fact> Public Sub List_UntickedFileStaysOut()
        Put("a.txt", "1") : Put("b.txt", "2")
        Dim jobs = {New Job With {.Folder = _f, .Archive = _a}}, run As New JobRunner(_e, Function(x, w) "")
        run.Compare(jobs, CancellationToken.None, Sub(p) Return, Sub(x) Return)
        jobs(0).Result.Items.Single(Function(i) i.Rel = "b.txt").Checked = False : jobs(0).Unticked.Add("b.txt") : run.Recount(jobs(0))
        Assert.Equal(1, jobs(0).Plan.Adds)
        run.Sync(jobs, CancellationToken.None, Sub(p) Return, Sub(x) Return)
        Assert.Equal(JobStatus.Done, jobs(0).Status) : Assert.Equal(1, jobs(0).LastReport.Added)
        Assert.Equal(ItemState.OnlyFolder, StateOf(Cmp(), "b.txt"))
    End Sub

    <Fact> Public Sub List_TestFindsADamagedArchive()
        Dim noise(200000) As Byte : Call New Random(5).NextBytes(noise)
        File.WriteAllBytes(Path.Combine(_f, "noise.bin"), noise) : Put("a.txt", "1")
        Dim jobs = {New Job With {.Folder = _f, .Archive = _a}}, run As New JobRunner(_e, Function(x, w) "")
        Dim test = Sub() run.Test(jobs, CancellationToken.None, Sub(p) Return, Sub(x) Return)
        test()
        Assert.Equal(JobStatus.Failed, jobs(0).Status) ' there is no archive yet
        run.Compare(jobs, CancellationToken.None, Sub(p) Return, Sub(x) Return)
        run.Sync(jobs, CancellationToken.None, Sub(p) Return, Sub(x) Return)
        Dim good = File.ReadAllBytes(_a)
        test()
        Assert.Equal(JobStatus.Done, jobs(0).Status) : Assert.EndsWith("(2)", jobs(0).Tested)
        Assert.Equal(good, File.ReadAllBytes(_a))
        good(100000) = CByte(good(100000) Xor 255) : File.WriteAllBytes(_a, good)
        test()
        Assert.Equal(JobStatus.Failed, jobs(0).Status) : Assert.Equal("", jobs(0).Tested) : Assert.NotEqual("", jobs(0).Message)
    End Sub

    <Fact> Public Sub List_AsksForThePasswordOnce()
        Put("a.txt", "1") : RarCmd(_f, "a", "-idq", "-ppw1", _a, "a.txt") : Put("b.txt", "2")
        Dim asked = 0, answers = {"bad", "pw1"}
        Dim run As New JobRunner(_e, Function(j, w)
                                         asked += 1
                                         Return answers(asked - 1)
                                     End Function)
        Dim jobs = {New Job With {.Folder = _f, .Archive = _a}}
        run.Compare(jobs, CancellationToken.None, Sub(p) Return, Sub(j) Return)
        run.Sync(jobs, CancellationToken.None, Sub(p) Return, Sub(j) Return)
        Assert.Equal(JobStatus.Done, jobs(0).Status) : Assert.Equal(2, asked)
        Assert.All(Cmp("pw1").Archive.Entries, Sub(x) Assert.True(x.Encrypted))
    End Sub

    <Fact> Public Sub List_FindsThePartner()
        File.WriteAllText(_f & Path.GetExtension(_a), "x")
        Assert.Equal(_f, Job.FromArchive(_f & Path.GetExtension(_a)).Folder)
        Assert.Equal(_f & Path.GetExtension(_a), Job.FromFolder(_f).Archive)
        Assert.Equal("", Job.FromArchive(_a).Folder)
    End Sub

    <Fact> Public Sub LevelIsKept()
        File.WriteAllLines(Path.Combine(_f, "big.txt"), Enumerable.Range(1, 60000).Select(Function(i) i.ToString()))
        For Each wanted In {0, 1, 5}
            If File.Exists(_a) Then File.Delete(_a)
            _e.Sync(Cmp(), Direction.FolderToRar, False, "", True, CancellationToken.None, Sub(p) Return, wanted)
            Dim c = Cmp(), how = Engine.PackingOf(c.Archive, _f, c.Items, -1)
            If Kind <> ArchiveKind.SevenZip OrElse wanted = 0 Then
                Assert.True(how.Known) : Assert.Equal(If(Kind = ArchiveKind.Omni AndAlso wanted = 1, 2, wanted), how.Level)
            Else
                Assert.False(how.Known) : Assert.Equal(3, how.Level)
            End If
        Next
    End Sub

    <Fact> Public Sub Recompress_KeepsEveryFile()
        File.WriteAllLines(Path.Combine(_f, "big.txt"), Enumerable.Range(1, 60000).Select(Function(i) i.ToString()))
        Put("sub\ένα.txt", "1") : Put("sub\κενό.txt", "") : Directory.CreateDirectory(Path.Combine(_f, "άδειος"))
        _e.Sync(Cmp(), Direction.FolderToRar, False, "", True, CancellationToken.None, Sub(p) Return, 1)
        Dim seen As New List(Of ProgressInfo)
        Dim r = _e.Recompress(Cmp().Archive, 5, "", CancellationToken.None, Sub(p) seen.Add(p))
        Assert.True(Kind = ArchiveKind.SevenZip OrElse r.NewSize < r.OldSize) : Assert.Empty(r.Problems) : AllSame()
        Assert.Contains(Cmp().Items, Function(i) i.Rel = "άδειος" AndAlso i.InRar IsNot Nothing)
        Assert.Equal(seen.Select(Function(p) p.Percent).OrderBy(Function(v) v), seen.Select(Function(p) p.Percent))
        Assert.Contains(_bin, Function(b) b.EndsWith(Path.GetExtension(_a)))
        If Kind <> ArchiveKind.SevenZip Then Assert.Equal(5, Engine.PackingOf(Cmp().Archive, _f, Cmp().Items, -1).Level)
    End Sub

    <Fact> Public Sub Recompress_KeepsThePassword()
        Put("a.txt", "secret") : RarCmd(_f, "a", "-idq", If(Kind = ArchiveKind.Zip, "-p", "-hp") & "pw1", _a, "a.txt")
        Assert.Throws(Of PasswordNeededException)(Sub() _e.Recompress(Cmp("pw1").Archive, 5, "", CancellationToken.None, Sub(p) Return))
        Assert.Throws(Of PasswordNeededException)(Sub() _e.Recompress(Cmp("pw1").Archive, 5, "bad", CancellationToken.None, Sub(p) Return))
        _e.Recompress(Cmp("pw1").Archive, 5, "pw1", CancellationToken.None, Sub(p) Return)
        Dim c = Cmp("pw1").Archive
        Assert.All(c.Entries, Sub(x) Assert.True(x.Encrypted)) : Assert.Equal(Kind <> ArchiveKind.Zip, c.HeadersEncrypted)
        File.Delete(Path.Combine(_f, "a.txt")) : Go(Direction.RarToFolder, False, "pw1")
        Assert.Equal("secret", File.ReadAllText(Path.Combine(_f, "a.txt")))
    End Sub

    <Fact> Public Sub Recompress_DamagedOrStopped_ChangesNothing()
        Dim rnd(300000) As Byte
        Call New Random(5).NextBytes(rnd)
        File.WriteAllBytes(Path.Combine(_f, "bad.bin"), rnd) : Go(Direction.FolderToRar, False)
        Dim cts As New CancellationTokenSource(), good = File.ReadAllBytes(_a)
        Assert.ThrowsAny(Of OperationCanceledException)(Sub() _e.Recompress(Cmp().Archive, 5, "", cts.Token, Sub(p) cts.Cancel()))
        Assert.Equal(good, File.ReadAllBytes(_a))
        For i = 150000 To 150020 : good(i) = CByte(good(i) Xor 255) : Next
        File.WriteAllBytes(_a, good)
        Assert.ThrowsAny(Of SyncException)(Sub() _e.Recompress(Cmp().Archive, 5, "", CancellationToken.None, Sub(p) Return))
        Assert.Equal(good, File.ReadAllBytes(_a))
        Assert.Empty(Directory.GetFileSystemEntries(_root, "~packtwin-*", SearchOption.AllDirectories))
    End Sub

    <Fact> Public Sub ProgressOnlyGrows_AndHasTime()
        Dim rnd(6000000) As Byte
        Call New Random(3).NextBytes(rnd)
        File.WriteAllBytes(Path.Combine(_f, "r 100%.bin"), rnd) : Go(Direction.FolderToRar, False)
        File.WriteAllBytes(Path.Combine(_f, "second.bin"), rnd.Reverse().ToArray())
        Dim seen As New List(Of ProgressInfo)
        _e.Sync(Cmp(), Direction.FolderToRar, False, "", True, CancellationToken.None, Sub(p) seen.Add(p))
        Assert.All(seen, Sub(p) Assert.InRange(p.Percent, 0, 100)) : Assert.All(seen, Sub(p) Assert.True(p.SecondsLeft >= 0))
        Assert.Equal(seen.Select(Function(p) p.Percent).OrderBy(Function(v) v), seen.Select(Function(p) p.Percent))
        Assert.True(seen.Last().Percent > 40) : Assert.True(seen.Last().SecondsLeft < 2)
    End Sub

    <Fact> Public Sub DamagedFile_LeavesTheOldOneInPlace()
        Dim rnd(300000) As Byte
        Call New Random(5).NextBytes(rnd)
        File.WriteAllBytes(Path.Combine(_f, "bad.bin"), rnd) : Go(Direction.FolderToRar, False)
        Dim b = File.ReadAllBytes(_a)
        For i = 150000 To 150020 : b(i) = CByte(b(i) Xor 255) : Next
        File.WriteAllBytes(_a, b)
        Put("bad.bin", "mine")
        Dim r = Go(Direction.RarToFolder, False)
        Assert.Single(r.Problems) : Assert.Equal(0, r.Replaced)
        Assert.Equal("mine", File.ReadAllText(Path.Combine(_f, "bad.bin")))
    End Sub

    Protected Function AnyCompare(file As String) As CompareResult
        Return _e.Compare(_f, file, "", Nothing, True, CancellationToken.None, Sub(p) Return)
    End Function
End Class

Public Class ZipTests
    Inherits SyncTests
    Public Sub New()
        MyBase.New(ArchiveKind.Zip)
    End Sub

    <Fact> Public Sub CommentOfTheOwner_IsKept()
        File.WriteAllLines(Path.Combine(_f, "big.txt"), Enumerable.Range(1, 60000).Select(Function(i) i.ToString()))
        RarCmd(_f, "a", _a, "big.txt")
        Dim mine = System.Text.Encoding.UTF8.GetBytes("Δικό μου σχόλιο")
        ZipNote.Write(_a, mine, -1)
        Assert.False(Engine.PackingOf(Cmp().Archive, _f, Cmp().Items, -1).Known)
        Put("x.txt", "1") : Go(Direction.FolderToRar, False)
        Assert.Equal(mine, ZipNote.Read(_a)) ' the level was only a guess, so it is not written
        Put("y.txt", "2") : _e.Sync(Cmp(), Direction.FolderToRar, False, "", True, CancellationToken.None, Sub(p) Return, 5)
        Put("z.txt", "3") : Go(Direction.FolderToRar, False)
        Assert.Equal("Δικό μου σχόλιο" & vbCrLf & "PackTwin: compression level 5 of 5", System.Text.Encoding.UTF8.GetString(ZipNote.Read(_a)))
        _e.Recompress(Cmp().Archive, 1, "", CancellationToken.None, Sub(p) Return)
        Assert.Equal("Δικό μου σχόλιο" & vbCrLf & "PackTwin: compression level 1 of 5", System.Text.Encoding.UTF8.GetString(ZipNote.Read(_a)))
        AllSame()
    End Sub
End Class

Public Class SevenZipTests
    Inherits SyncTests
    Public Sub New()
        MyBase.New(ArchiveKind.SevenZip)
    End Sub

    <Fact> Public Sub Parts_AreReadOnly()
        Dim rnd(300000) As Byte
        Call New Random(1).NextBytes(rnd)
        File.WriteAllBytes(Path.Combine(_f, "big.bin"), rnd)
        RarCmd(_f, "a", "-v100k", _a, "big.bin")
        Dim c = AnyCompare(_a & ".001")
        Assert.True(c.Archive.IsVolume) : Assert.Equal(ItemState.Same, StateOf(c, "big.bin"))
        File.Delete(Path.Combine(_f, "big.bin"))
        c = AnyCompare(_a & ".002")
        Assert.Equal(1, _e.Sync(c, Direction.RarToFolder, False, "", True, CancellationToken.None, Sub(p) Return).Added)
    End Sub
End Class

Public Class OmniTests
    Inherits SyncTests
    Public Sub New()
        MyBase.New(ArchiveKind.Omni)
    End Sub

    <Fact> Public Sub RecoveryCommentAndLevel_AreKept()
        File.WriteAllLines(Path.Combine(_f, "big.txt"), Enumerable.Range(1, 60000).Select(Function(i) i.ToString())) : Put("old.txt", "x")
        Dim o = OmniEngine.Defaults() : o.Recovery = 5 : o.Level = OmniEngine.Level.Normal
        OmniEngine.Pack(_a, Directory.GetFiles(_f).Select(Function(x) (x, Path.GetFileName(x))), o, New OmniEngine.Job)
        Using a As New OmniEngine.Archive(_a) : a.SetComment("Σχόλιο", New OmniEngine.Job) : End Using
        Dim check = Sub(level As OmniEngine.Level)
                        Using a As New OmniEngine.Archive(_a)
                            Assert.Equal("Σχόλιο", a.Comment) : Assert.Equal(5, a.Recovery) : Assert.Equal(level, a.Level.Value)
                        End Using
                    End Sub
        Put("new.txt", "n") : File.Delete(Path.Combine(_f, "old.txt"))
        Dim r = Go(Direction.FolderToRar, True)
        Assert.Empty(r.Problems) : Assert.Equal((1, 1), (r.Added, r.Deleted)) : AllSame() : check(OmniEngine.Level.Normal)
        _e.Recompress(Cmp().Archive, 5, "", CancellationToken.None, Sub(p) Return)
        AllSame() : check(OmniEngine.Level.Best)
    End Sub

    <Fact> Public Sub ArchiveOfAnOlderEngine_IsReadAndChanged()
        File.Copy(Path.Combine(AppContext.BaseDirectory, "samples", "v04.omni"), _a)
        Assert.Equal(2, OmniTool.FormatOf(_a))
        Dim before = Go(Direction.RarToFolder, False)
        Assert.Empty(before.Problems) : Assert.NotEqual(0, before.Added) : AllSame()
        Put("new.txt", "n") : Go(Direction.FolderToRar, False)
        AllSame() : Assert.Equal(OmniTool.NewestFormat, OmniTool.FormatOf(_a))
    End Sub

    <Fact> Public Sub NewArchive_TakesTheUsualLevel()
        Put("a.txt", "1") : Go(Direction.FolderToRar, False)
        Using a As New OmniEngine.Archive(_a) : Assert.Equal(OmniEngine.Level.Fast, a.Level.Value) : End Using
    End Sub

    <Fact> Public Sub FileThatCantBeRead_KeepsTheOldOne()
        If Not OperatingSystem.IsWindows() Then Return
        Put("a.txt", "1") : Put("b.txt", "2") : Go(Direction.FolderToRar, False)
        Put("a.txt", "11", 5) : Put("b.txt", "22", 5)
        Using New FileStream(Path.Combine(_f, "a.txt"), FileMode.Open, FileAccess.ReadWrite, FileShare.None)
            Dim r = Go(Direction.FolderToRar, False)
            Assert.Equal(1, r.Replaced) : Assert.Single(r.Problems)
        End Using
        Dim c = Cmp()
        Assert.Equal(1L, c.Archive.Entries.Single(Function(e) e.Rel = "a.txt").Size) : Assert.Equal(ItemState.Same, StateOf(c, "b.txt"))
    End Sub
End Class

Public Class RarTests
    Inherits SyncTests
    Public Sub New()
        MyBase.New(ArchiveKind.Rar)
    End Sub

    <Fact> Public Sub Recompress_KeepsSolidRecoveryAndComment()
        Dim note = Path.Combine(_root, "note.txt"), again = Path.Combine(_root, "again.txt")
        File.WriteAllText(note, "Σχόλιο" & vbCrLf & "δύο")
        Put("a.txt", "1") : Put("b.txt", "2")
        RarCmd(_f, "a", "-idq", "-s", "-rr3", "-scfc", "-z" & note, _a, "a.txt", "b.txt")
        _e.Recompress(Cmp().Archive, 5, "", CancellationToken.None, Sub(p) Return)
        Dim c = Cmp().Archive
        Assert.True(c.IsSolid) : Assert.True(c.HasRecovery)
        RarCmd(_f, "cw", "-idq", "-scfc", _a, again)
        Assert.Equal(File.ReadAllText(note), File.ReadAllText(again).TrimEnd())
    End Sub

    <Fact> Public Sub VolumesAndLocked_AreReadOnly()
        Dim rnd(300000) As Byte
        Call New Random(1).NextBytes(rnd)
        File.WriteAllBytes(Path.Combine(_f, "big.bin"), rnd) : Put("q.txt", "q")
        RarCmd(_f, "a", "-idq", "-v100k", Path.Combine(_root, "v.rar"), "big.bin", "q.txt")
        Dim c = _e.Compare(_f, Path.Combine(_root, "v.part2.rar"), "", Nothing, True, CancellationToken.None, Sub(p) Return)
        Assert.True(c.Archive.IsVolume) : Assert.Equal(2, c.Items.Count)
        Assert.All(c.Items, Sub(i) Assert.Equal(ItemState.Same, i.State))
        File.Delete(Path.Combine(_f, "big.bin"))
        c = _e.Compare(_f, Path.Combine(_root, "v.part1.rar"), "", Nothing, True, CancellationToken.None, Sub(p) Return)
        Assert.Equal(1, _e.Sync(c, Direction.RarToFolder, False, "", True, CancellationToken.None, Sub(p) Return).Added)
        Assert.Equal(rnd, File.ReadAllBytes(Path.Combine(_f, "big.bin")))
        RarCmd(_f, "a", "-idq", "-k", _a, "q.txt")
        Assert.Throws(Of SyncException)(Sub() Go(Direction.FolderToRar, False))
    End Sub

    <Fact> Public Sub References_Solid_Recovery()
        Dim rnd(200000) As Byte
        Call New Random(1).NextBytes(rnd)
        File.WriteAllBytes(Path.Combine(_f, "one.bin"), rnd) : File.WriteAllBytes(Path.Combine(_f, "two.bin"), rnd) : Put("t.txt", "t")
        RarCmd(_f, "a", "-idq", "-oi", "-s", "-rr5", _a, "one.bin", "two.bin", "t.txt")
        AllSame()
        ' Replacing the source of a reference would break the copy that points to it, so it is refused.
        Put("one.bin", "small", 90)
        Dim r = Go(Direction.FolderToRar, False)
        Assert.Equal(0, r.Replaced) : Assert.Single(r.Problems)
        File.Delete(Path.Combine(_f, "two.bin"))
        Assert.Equal(1, Go(Direction.RarToFolder, False).Added)
        Assert.Equal(rnd, File.ReadAllBytes(Path.Combine(_f, "two.bin")))
    End Sub
End Class

Public Class PlainTests
    <Theory> <InlineData(2.0, "a few seconds")> <InlineData(41.0, "45 sec")> <InlineData(57.0, "1 min")> <InlineData(60.0, "1 min")> <InlineData(95.0, "1 min 40 sec")> <InlineData(598.0, "10 min")> <InlineData(1500.0, "25 min")> <InlineData(3599.0, "1 h 0 min")> <InlineData(7500.0, "2 h 5 min")>
    Public Sub TimeText(seconds As Double, expected As String)
        Lang.Greek = False
        Try
            Assert.Equal(expected, Fmt.Time(seconds))
        Finally
            Lang.Greek = True
        End Try
    End Sub

    <Fact> Public Sub UpdateVersions()
        Assert.True(UpdateLogic.IsNewer(UpdateLogic.ParseVersion("1.0.10"), New Version(1, 0, 9, 0)))
        Assert.False(UpdateLogic.IsNewer(UpdateLogic.ParseVersion("1.0.0"), New Version(1, 0, 0, 0)))
        Assert.Equal(New String("a"c, 64), UpdateLogic.HashFromSums(New String("A"c, 64) & "  x.zip", "x.zip"))
    End Sub

    <Fact> Public Sub ClockText()
        Assert.Equal({"00:08", "02:05", "1:02:05"}, {8L, 125L, 3725L}.Select(Function(x) Fmt.Clock(x)))
    End Sub

    <Theory> <InlineData("..\a", False)> <InlineData("\a", False)> <InlineData("C:\a", False)> <InlineData("a\..\b", False)> <InlineData("a?b", False)> <InlineData("a\b.txt", True)>
    Public Sub SafeNames(n As String, ok As Boolean)
        Assert.Equal(ok, Paths.IsSafe(n))
    End Sub
End Class
