Imports System.IO
Imports System.IO.Hashing
Imports System.Text
Imports System.Threading

Public Class Engine
    Private ReadOnly _tools As Func(Of ArchiveKind, ArchiveTool)
    Private ReadOnly _book As SpeedBook
    ''' <summary>Sends files to the Recycle Bin. Files that still exist afterwards were not removed.</summary>
    Private ReadOnly _recycle As Action(Of IReadOnlyList(Of String))

    Public Sub New(tools As Func(Of ArchiveKind, ArchiveTool), recycle As Action(Of IReadOnlyList(Of String)), book As SpeedBook)
        _tools = tools
        _book = book
        _recycle = recycle
    End Sub

    ' ---------------------------------------------------------------- reading

    ''' <summary>photos.part3.rar is opened from photos.part1.rar.</summary>
    Public Shared Function FirstVolume(archive As String) As String
        If RegularExpressions.Regex.IsMatch(archive, "\.(7z|zip)\.\d{3}$", RegularExpressions.RegexOptions.IgnoreCase) Then
            Dim start = archive.Substring(0, archive.Length - 3) & "001"
            Return If(File.Exists(start), start, archive)
        End If
        Dim m = RegularExpressions.Regex.Match(archive, "^(.*\.part)(\d+)(\.rar)$", RegularExpressions.RegexOptions.IgnoreCase)
        If Not m.Success OrElse Integer.Parse(m.Groups(2).Value) = 1 Then Return archive
        Dim first = m.Groups(1).Value & "1".PadLeft(m.Groups(2).Length, "0"c) & m.Groups(3).Value
        Return If(File.Exists(first), first, archive)
    End Function

    Public Shared Function ScanFolder(folder As String, exclude As String, result As CompareResult, ct As CancellationToken) As List(Of Entry)
        Dim list As New List(Of Entry), stack As New Stack(Of DirectoryInfo)
        Dim root = New DirectoryInfo(folder)
        stack.Push(root)
        While stack.Count > 0
            ct.ThrowIfCancellationRequested()
            Dim d = stack.Pop()
            Dim children As FileSystemInfo()
            Try
                children = d.GetFileSystemInfos()
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                If d Is root Then Throw New SyncException(T("Δεν ανοίγει ο φάκελος: ", "The folder can't be opened: ") & ex.Message)
                result.Unreadable.Add(Path.GetRelativePath(folder, d.FullName).Replace("/"c, "\"c))
                Continue While
            End Try
            For Each c In children
                If c.Name.StartsWith(Paths.TempMark, StringComparison.OrdinalIgnoreCase) Then Continue For
                If exclude <> "" AndAlso String.Equals(c.FullName, exclude, StringComparison.OrdinalIgnoreCase) Then Continue For
                If c.LinkTarget IsNot Nothing Then result.SkippedLinks += 1 : Continue For
                Dim e As New Entry With {.Rel = Path.GetRelativePath(folder, c.FullName).Replace("/"c, "\"c), .TimeUtc = c.LastWriteTimeUtc}
                Dim sub1 = TryCast(c, DirectoryInfo)
                If sub1 IsNot Nothing Then
                    e.IsDir = True
                    stack.Push(sub1)
                Else
                    e.Size = DirectCast(c, FileInfo).Length
                End If
                list.Add(e)
            Next
        End While
        Return list
    End Function

    ''' <summary>
    ''' "Add to archive" on a folder stores Photos\a.jpg, not a.jpg. When everything in the ¤ is in one top folder
    ''' with the name of the chosen folder, that top folder is the match.
    ''' </summary>
    Public Shared Function GuessPrefix(folder As String, info As ArchiveInfo, folderEntries As List(Of Entry)) As String
        Dim tops = TopFolders(info)
        Dim name = Path.GetFileName(Path.TrimEndingDirectorySeparator(folder))
        If tops.Count <> 1 OrElse Not tops(0).Equals(name, StringComparison.OrdinalIgnoreCase) Then Return ""
        If info.Entries.Any(Function(e) Not e.IsDir AndAlso Not e.Rel.Contains("\"c)) Then Return ""
        If folderEntries.Any(Function(e) e.IsDir AndAlso e.Rel.Equals(name, StringComparison.OrdinalIgnoreCase)) Then Return ""
        Return tops(0)
    End Function

    Public Shared Function TopFolders(info As ArchiveInfo) As List(Of String)
        Return info.Entries.Where(Function(e) e.IsDir OrElse e.Rel.Contains("\"c)).
            Select(Function(e) e.Rel.Split("\"c)(0)).Distinct(StringComparer.OrdinalIgnoreCase).
            OrderBy(Function(s) s, StringComparer.CurrentCultureIgnoreCase).ToList()
    End Function

    ''' <param name="prefix">Folder inside the ¤, or Nothing to find it.</param>
    Public Function Compare(folder As String, archive As String, password As String, prefix As String, checkContents As Boolean,
                            ct As CancellationToken, report As Action(Of ProgressInfo)) As CompareResult
        folder = Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder))
        archive = FirstVolume(Path.GetFullPath(archive))
        If Not Directory.Exists(folder) Then Throw New SyncException(T("Ο φάκελος δεν υπάρχει.", "The folder does not exist."))
        Dim res As New CompareResult With {.Folder = folder}
        report(New ProgressInfo With {.Text = T("Διαβάζω το ¤…", "Reading the ¤…")})
        Dim kind = ArchiveTool.KindOf(archive)
        If Not kind.HasValue Then Throw New SyncException(T("Αυτό το αρχείο δεν είναι RAR, ZIP, 7z ή .omni.", "This file is not a RAR, ZIP, 7z or .omni."))
        res.Archive = If(File.Exists(archive), _tools(kind.Value).List(archive, password, ct),
                         New ArchiveInfo With {.FilePath = archive, .Stamp = "-", .Kind = kind.Value})
        If archive.EndsWith(".001", StringComparison.Ordinal) Then res.Archive.IsVolume = True
        report(New ProgressInfo With {.Text = T("Διαβάζω τον φάκελο…", "Reading the folder…")})
        Dim left = ScanFolder(folder, archive, res, ct)
        res.Prefix = If(prefix, GuessPrefix(folder, res.Archive, left))

        Dim items As New Dictionary(Of String, CompareItem)(StringComparer.OrdinalIgnoreCase)
        For Each e In left
            items(e.Rel) = New CompareItem With {.Rel = e.Rel, .IsDir = e.IsDir, .InFolder = e, .State = ItemState.OnlyFolder}
        Next
        Dim cut = If(res.Prefix = "", 0, res.Prefix.Length + 1)
        For Each e In res.Archive.Entries
            If cut > 0 AndAlso Not e.Rel.StartsWith(res.Prefix & "\", StringComparison.OrdinalIgnoreCase) Then Continue For
            Dim rel = e.Rel.Substring(cut)
            Dim it As CompareItem = Nothing
            If e.IsSpecial Then
                res.SkippedLinks += 1
                If items.TryGetValue(rel, it) Then it.State = ItemState.Conflict
                Continue For
            End If
            If Not items.TryGetValue(rel, it) Then
                items(rel) = New CompareItem With {.Rel = rel, .IsDir = e.IsDir, .InRar = e,
                    .State = If(Paths.IsSafe(rel), ItemState.OnlyRar, ItemState.Conflict)}
            Else
                it.InRar = e
                it.State = If(it.IsDir <> e.IsDir, ItemState.Conflict, ItemState.Same)
            End If
        Next
        ' Some archives list a\b.txt without listing the folder a.
        For Each it In items.Values.ToList()
            If it.InRar Is Nothing Then Continue For
            Dim p = Paths.ParentOf(it.Rel)
            While p <> ""
                Dim pi As CompareItem = Nothing
                If items.TryGetValue(p, pi) Then
                    If pi.IsDir AndAlso pi.State = ItemState.OnlyFolder Then pi.State = ItemState.Same
                    If Not pi.IsDir Then pi.State = ItemState.Conflict
                End If
                p = Paths.ParentOf(p)
            End While
        Next
        ' Nothing under a conflict is touched.
        For Each it In items.Values
            Dim p = Paths.ParentOf(it.Rel)
            While p <> ""
                Dim pi As CompareItem = Nothing
                If items.TryGetValue(p, pi) AndAlso pi.State = ItemState.Conflict Then it.State = ItemState.Conflict : Exit While
                p = Paths.ParentOf(p)
            End While
        Next

        Dim both = items.Values.Where(Function(i) i.State = ItemState.Same AndAlso Not i.IsDir AndAlso i.InRar IsNot Nothing).ToList()
        Dim toHash As New List(Of CompareItem)
        If checkContents AndAlso res.Archive.Exists Then
            _tools(res.Archive.Kind).FillSums(res.Archive, both.Where(Function(i) i.InFolder.Size = i.InRar.Size AndAlso Not i.InRar.Crc.HasValue).Select(Function(i) i.InRar).ToList(), password, ct,
                                              Sub(n) report(New ProgressInfo With {.Text = T("Διαβάζω τα περιεχόμενα του ¤…", "Reading the contents of the ¤…"), .Percent = n}))
        End If
        For Each it In both
            it.State = ByDate(it)
            If it.InFolder.Size <> it.InRar.Size Then
                If it.State = ItemState.Same Then it.State = ItemState.Differs
            ElseIf it.State <> ItemState.Same OrElse checkContents Then
                If it.InRar.Crc.HasValue Then toHash.Add(it) Else res.Unverified += 1
            End If
        Next
        Dim clock = Diagnostics.Stopwatch.StartNew()
        Dim total = Math.Max(1L, toHash.Sum(Function(i) i.InFolder.Size)), done = 0L
        For Each it In toHash
            Dim crc = CrcOf(Paths.Under(folder, it.Rel), ct,
                            Sub(n)
                                done += n
                                report(New ProgressInfo With {.Text = T("Ελέγχω τα περιεχόμενα…", "Checking the contents…"), .Percent = Math.Min(100, done * 100.0 / total),
                                    .SecondsLeft = If(clock.Elapsed.TotalSeconds < 1, -1, clock.Elapsed.TotalSeconds * (total - done) / Math.Max(1, done))})
                            End Sub)
            If crc.HasValue Then
                If crc.Value = it.InRar.Crc.Value Then
                    it.State = ItemState.Same
                ElseIf it.State = ItemState.Same Then
                    it.State = ItemState.Differs
                End If
            Else
                res.Unreadable.Add(it.Rel)
            End If
        Next
        res.Items = items.Values.OrderBy(Function(i) i.Rel, StringComparer.CurrentCultureIgnoreCase).ToList()
        Return res
    End Function

    Private Shared Function SameTime(a As Entry, inRar As Entry) As Boolean
        Return Math.Abs((a.TimeUtc - inRar.TimeUtc).TotalSeconds) <= 2 OrElse Math.Abs((a.TimeUtc - inRar.OtherTimeUtc).TotalSeconds) <= 2
    End Function

    ''' <summary>FAT drives and old ¤s keep time in steps of two seconds.</summary>
    Private Shared Function ByDate(it As CompareItem) As ItemState
        Dim diff = (it.InFolder.TimeUtc - it.InRar.TimeUtc).TotalSeconds
        If SameTime(it.InFolder, it.InRar) Then Return ItemState.Same
        Return If(diff > 0, ItemState.NewerFolder, ItemState.NewerRar)
    End Function

    ''' <summary>Checksums already worked out, so the second look just before the job doesn't read every file again.</summary>
    Private ReadOnly _sums As New Dictionary(Of String, (Size As Long, Ticks As Long, Crc As UInteger))(StringComparer.OrdinalIgnoreCase)

    ''' <summary>A comparison the user asks for reads the files themselves, also those whose size and date are as before.</summary>
    Public Sub ForgetSums()
        _sums.Clear()
    End Sub

    Private Function CrcOf(path As String, ct As CancellationToken, onBytes As Action(Of Long)) As UInteger?
        Try
            Dim f As New FileInfo(path), size = f.Length, ticks = f.LastWriteTimeUtc.Ticks, known As (Size As Long, Ticks As Long, Crc As UInteger) = Nothing
            If _sums.TryGetValue(path, known) AndAlso known.Size = size AndAlso known.Ticks = ticks Then
                onBytes(size)
                Return known.Crc
            End If
            Dim h As New Crc32(), buf(1024 * 1024 - 1) As Byte
            Using fs As New FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete, 1, FileOptions.SequentialScan)
                Do
                    ct.ThrowIfCancellationRequested()
                    Dim n = fs.Read(buf, 0, buf.Length)
                    If n = 0 Then Exit Do
                    If n = buf.Length Then h.Append(buf) Else h.Append(buf.AsMemory(0, n).ToArray())
                    onBytes(n)
                Loop
            End Using
            _sums(path) = (size, ticks, h.GetCurrentHashAsUInt32())
            Return h.GetCurrentHashAsUInt32()
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Return Nothing
        End Try
    End Function

    ' ---------------------------------------------------------------- changing

    Public Shared Function Chosen(res As CompareResult, dir As Direction, deleteExtra As Boolean) As List(Of (Item As CompareItem, What As Act))
        Return res.Items.Where(Function(i) i.Checked).Select(Function(i) (Item:=i, What:=i.ActionFor(dir, deleteExtra))).
            Where(Function(x) x.What <> Act.None).ToList()
    End Function

    Public Function Sync(res As CompareResult, dir As Direction, deleteExtra As Boolean, password As String, testAll As Boolean,
                         ct As CancellationToken, report As Action(Of ProgressInfo), Optional level As Integer = -1) As SyncReport
        Dim plan = Chosen(res, dir, deleteExtra)
        Dim rep As New SyncReport()
        If plan.Count = 0 Then Return rep
        If ArchiveTool.StampOf(res.Archive.FilePath) <> res.Archive.Stamp Then Throw Changed(Path.GetFileName(res.Archive.FilePath))
        For Each p In plan
            If p.Item.InFolder IsNot Nothing AndAlso Not p.Item.IsDir Then
                Dim f As New FileInfo(Paths.Under(res.Folder, p.Item.Rel))
                If Not f.Exists OrElse f.Length <> p.Item.InFolder.Size OrElse f.LastWriteTimeUtc <> p.Item.InFolder.TimeUtc Then Throw Changed(p.Item.Rel)
            ElseIf p.Item.InFolder Is Nothing AndAlso dir = Direction.RarToFolder AndAlso Not p.Item.IsDir AndAlso
                   File.Exists(Paths.Under(res.Folder, p.Item.Rel)) Then
                Throw Changed(p.Item.Rel)
            End If
        Next
        If dir = Direction.FolderToRar Then ToArchive(res, plan, password, testAll, level, ct, report, rep) Else ToFolder(res, plan, password, ct, report, rep)
        Return rep
    End Function

    Private Shared Function Changed(name As String) As SyncException
        Return New SyncException(T($"Το «{name}» άλλαξε μετά τη σύγκριση. Δεν πείραξα τίποτα. Κάνε ξανά σύγκριση.",
                                   $"""{name}"" changed after the comparison. Nothing was touched. Compare again."))
    End Function

    Private Shared Sub TryDelete(file As String)
        Try
            If Not IO.File.Exists(file) Then Return
            If (IO.File.GetAttributes(file) And FileAttributes.ReadOnly) <> 0 Then IO.File.SetAttributes(file, FileAttributes.Normal)
            IO.File.Delete(file)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
        End Try
    End Sub

    ''' <summary>Removes what this job left next to the archive, also after Stop: PackTwin's own files and those of 7-Zip and Rar.exe.</summary>
    Private Shared Sub Sweep(home As String, work As String, since As Date)
        For Each f In Directory.GetFiles(home, Path.GetFileNameWithoutExtension(work) & "*") : TryDelete(f) : Next
        For Each f In Directory.GetFiles(home, "__rar_*").Where(Function(x) File.GetCreationTimeUtc(x) >= since) : TryDelete(f) : Next
    End Sub

    Friend Shared Sub NeedSpace(folder As String, bytes As Long)
        Dim free As Long
        Try
            free = New DriveInfo(Path.GetPathRoot(folder)).AvailableFreeSpace
        Catch ex As Exception
            Return ' network folders can't tell
        End Try
        If free < bytes Then Throw New SyncException(T($"Χρειάζονται {Fmt.Size(bytes)} ελεύθερα στον δίσκο και υπάρχουν {Fmt.Size(free)}. Δεν πείραξα τίποτα.",
                                                       $"{Fmt.Size(bytes)} of free disk space is needed and there is {Fmt.Size(free)}. Nothing was touched."))
    End Sub

    ''' <summary>One wrong password would otherwise put files with two passwords in the same archive.</summary>
    Private Shared Sub CheckPassword(tool As ArchiveTool, arc As ArchiveInfo, password As String, ct As CancellationToken)
        If password = "" OrElse Not arc.Exists OrElse arc.HeadersEncrypted Then Return
        Dim e = arc.Entries.Where(Function(x) x.Encrypted AndAlso x.Size > 0 AndAlso Not x.IsDir AndAlso x.Target = "").OrderBy(Function(x) x.Size).FirstOrDefault()
        If e Is Nothing Then Return
        Dim r = tool.Test(arc.FilePath, {e.Rel}, password, ct, Nothing)
        If r.BadPassword Then Throw New PasswordNeededException(True)
        If r.Failed Then Throw New SyncException(T("Δεν μπόρεσα να ελέγξω τον κωδικό. Δεν πείραξα τίποτα", "The password could not be checked. Nothing was touched") & tool.Explain(r))
    End Sub

    ' ---------------------------------------------------------------- compression level and time

    ''' <param name="level">0-5, or -1 for "like the archive".</param>
    Public Shared Function PackingOf(arc As ArchiveInfo, folder As String, items As List(Of CompareItem), level As Integer) As Packing
        Dim p As New Packing With {.HideNames = arc.HeadersEncrypted, .ZipCrypto = arc.ZipCrypto}
        Dim files = arc.Entries.Where(Function(e) Not e.IsDir AndAlso Not e.IsSpecial AndAlso e.Size > 0 AndAlso e.Target = "").ToList()
        ' Programs store small or already packed files as they are at any level, so those say nothing.
        Dim packed = files.Where(Function(e) e.Level <> 0 AndAlso e.Method <> "Copy").ToList()
        Dim told = packed.Where(Function(e) e.Level > 0).GroupBy(Function(e) e.Level).OrderByDescending(Function(g) g.Sum(Function(e) e.Size)).FirstOrDefault()
        If arc.SavedLevel >= 0 Then
            p.Level = arc.SavedLevel : p.Known = True
        ElseIf told IsNot Nothing Then
            p.Level = told.Key : p.Known = True
        ElseIf packed.Count = 0 AndAlso files.Count > 0 AndAlso items.Any(Function(i) i.State = ItemState.Same AndAlso Not i.IsDir AndAlso i.InFolder IsNot Nothing AndAlso i.InFolder.Size > 4096 AndAlso
                                                                         i.InRar IsNot Nothing AndAlso Shrinks(Paths.Under(folder, i.Rel))) Then
            p.Level = 0 : p.Known = True ' something that would shrink was stored: the archive was made without compression
        End If
        p.Method = If(packed.Where(Function(e) e.Method <> "").GroupBy(Function(e) e.Method).OrderByDescending(Function(g) g.Sum(Function(e) e.Size)).FirstOrDefault()?.Key, "")
        If files.Count > 0 Then p.DictBytes = files.Max(Function(e) e.DictBytes)
        If arc.Kind = ArchiveKind.Omni AndAlso Not p.Known Then p.Level = 2 ' the engine's own usual level: the next ones also take long to unpack
        If level >= 0 Then p.Level = level : p.Known = True
        Return p
    End Function

    Private Shared Function Shrinks(file As String) As Boolean
        Try
            Dim buf(65535) As Byte, n As Integer
            Using fs As New FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite Or FileShare.Delete) : n = fs.Read(buf, 0, buf.Length) : End Using
            Using ms As New MemoryStream()
                Using d As New IO.Compression.DeflateStream(ms, IO.Compression.CompressionLevel.Fastest, True) : d.Write(buf, 0, n) : End Using
                Return ms.Length < n * 0.8
            End Using
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Return False
        End Try
    End Function

    ''' <summary>What a solid archive must unpack and compress again when these files in it are replaced or deleted. New files are just added at the end.</summary>
    Private Shared Function Repack(arc As ArchiveInfo, hit As IEnumerable(Of CompareItem)) As List(Of Entry)
        Dim old = hit.Where(Function(i) Not i.IsDir AndAlso i.InRar IsNot Nothing).Select(Function(i) i.InRar).ToHashSet(), out As New List(Of Entry)
        If old.Count = 0 Then Return out
        Dim inside = arc.Entries.Where(Function(e) Not e.IsDir).ToList()
        If arc.Kind = ArchiveKind.Omni Then
            ' The engine doesn't say which files share a block. They follow each other, in blocks of up to 64 MB or so.
            Dim at = 0L, numbers = inside.Select(Function(e)
                                                     Dim b = at \ (64L * 1048576)
                                                     at += e.Size
                                                     Return b
                                                 End Function).ToList()
            Dim touched = Enumerable.Range(0, inside.Count).Where(Function(n) old.Contains(inside(n))).Select(Function(n) numbers(n)).ToHashSet()
            Return Enumerable.Range(0, inside.Count).Where(Function(n) touched.Contains(numbers(n)) AndAlso Not old.Contains(inside(n))).Select(Function(n) inside(n)).ToList()
        End If
        If Not arc.IsSolid Then Return out
        If arc.Kind = ArchiveKind.Rar Then Return inside
        Dim blocks = old.Select(Function(e) e.Block).ToHashSet()
        Return inside.Where(Function(e) blocks.Contains(e.Block)).ToList()
    End Function

    Private Shared Function Loads(entries As IEnumerable(Of Entry)) As IEnumerable(Of Load)
        Return entries.Where(Function(e) Not e.IsDir).Select(Function(e) New Load(e.Size, Load.ByName(e.Rel)))
    End Function
    ''' <summary>The larger files whose name says nothing are looked into: a small piece from the middle shows whether they shrink.</summary>
    Private Function Loads(folder As String, items As IEnumerable(Of CompareItem)) As IEnumerable(Of Load)
        Dim files = items.Where(Function(i) Not i.IsDir).ToList()
        For Each i In files.Where(Function(x) x.InFolder.Size > 1048576 AndAlso Not Load.ByName(x.Rel)).OrderByDescending(Function(x) x.InFolder.Size).Take(40)
            Dim name = Paths.Under(folder, i.InFolder.Rel), key = name & "|" & i.InFolder.Size
            If _packed.ContainsKey(key) Then Continue For
            Try
                Dim piece(65535) As Byte, small As New MemoryStream()
                Using fs As New FileStream(name, FileMode.Open, FileAccess.Read, FileShare.ReadWrite)
                    fs.Position = i.InFolder.Size \ 2
                    Dim n = fs.Read(piece, 0, piece.Length)
                    Using z As New IO.Compression.DeflateStream(small, IO.Compression.CompressionLevel.Fastest, True) : z.Write(piece, 0, n) : End Using
                    _packed(key) = small.Length > 0.95 * n
                End Using
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                _packed(key) = False
            End Try
        Next
        Return files.Select(Function(i)
                                Dim p = False
                                If Not _packed.TryGetValue(Paths.Under(folder, i.InFolder.Rel) & "|" & i.InFolder.Size, p) Then p = Load.ByName(i.Rel)
                                Return New Load(i.InFolder.Size, p)
                            End Function).ToList()
    End Function
    Private ReadOnly _packed As New Dictionary(Of String, Boolean)

    ''' <summary>The level matters for unpacking .omni.</summary>
    Private Shared Function ReadKey(what As String, arc As ArchiveInfo, Optional level As Integer = -1) As String
        If level < 0 Then level = If(arc.SavedLevel >= 0, arc.SavedLevel, 2)
        Return what & arc.Kind.ToString() & If(arc.Kind = ArchiveKind.Omni, level.ToString(), "")
    End Function

    ''' <summary>
    ''' Everything the finished archive will hold, when all of it is in the folder too: then it can be compressed from the start.
    ''' Nothing when something in the archive is not there, or could not be written again the same way.
    ''' </summary>
    Private Shared Function AllInFolder(res As CompareResult, puts As List(Of CompareItem), dels As List(Of CompareItem)) As List(Of CompareItem)
        Dim arc = res.Archive
        If Not arc.Exists OrElse Not arc.IsSolid Then Return Nothing
        If res.Prefix <> "" AndAlso arc.Kind <> ArchiveKind.Rar AndAlso Not Path.GetFileName(res.Folder).Equals(res.Prefix, StringComparison.OrdinalIgnoreCase) Then Return Nothing ' 7-Zip would need a copy of all the files
        If arc.AnyEncrypted AndAlso arc.Entries.Any(Function(e) Not e.IsDir AndAlso e.Size > 0 AndAlso Not e.Encrypted) Then Return Nothing
        Dim going As New HashSet(Of CompareItem)(dels), coming As New HashSet(Of CompareItem)(puts), items As New Dictionary(Of Entry, CompareItem)
        For Each i In res.Items
            If i.InRar IsNot Nothing Then items(i.InRar) = i
        Next
        Dim list As New List(Of CompareItem)(puts)
        For Each e In arc.Entries
            Dim i As CompareItem = Nothing
            If e.IsSpecial OrElse e.Target <> "" OrElse Not items.TryGetValue(e, i) Then Return Nothing
            If going.Contains(i) OrElse coming.Contains(i) Then Continue For
            If i.State <> ItemState.Same OrElse i.InFolder Is Nothing Then Return Nothing
            list.Add(i)
        Next
        Return list
    End Function

    ''' <summary>
    ''' The quicker of two ways, with its stages. Changing a solid archive compresses it again once for the files that go in and once more
    ''' for those that go out, so starting anew from the folder can take half the time. Fresh = Nothing: change the archive that is there.
    ''' </summary>
    Private Function Route(res As CompareResult, puts As List(Of CompareItem), dels As List(Of CompareItem), level As Integer, testAll As Boolean, copies As Boolean,
                           mayStartAnew As Boolean) As (Fresh As List(Of CompareItem), Stages As List(Of Stage), TestEverything As Boolean)
        Dim arc = res.Archive, key = arc.Kind.ToString() & level, test = ReadKey("test", arc, level)
        Dim size = If(arc.Exists, New FileInfo(arc.FilePath).Length, 0L), fresh1 = Loads(res.Folder, puts).ToList()
        If _tools(arc.Kind).InOnePass Then
            Dim one As New List(Of Stage)
            If arc.Exists AndAlso copies Then one.Add(New Stage("copy", Nothing, size))
            one.Add(New Stage(key, fresh1.Concat(Loads(Repack(arc, puts.Concat(dels)))), size))
            If testAll Then one.Add(New Stage(test, Loads(arc.Entries).Concat(fresh1)))
            one.Add(New Stage("check", Loads(arc.Entries).Concat(fresh1)))
            Return (Nothing, one, testAll)
        End If
        Dim forPuts = Repack(arc, puts), forDels = Repack(arc, dels), list As New List(Of Stage)
        ' Only what was compressed now needs a test. The rest was carried over as it was.
        Dim everything = testAll OrElse Not arc.Exists OrElse forPuts.Count + forDels.Count > 0
        If arc.Exists AndAlso copies Then list.Add(New Stage("copy", Nothing, size))
        If puts.Count > 0 Then list.Add(New Stage(key, Loads(forPuts).Concat(fresh1), size))
        If dels.Count > 0 Then list.Add(If(forDels.Count > 0, New Stage(key, Loads(forDels)), New Stage("delete", Nothing, size)))
        If everything OrElse puts.Count > 0 Then list.Add(New Stage(test, If(everything OrElse arc.IsSolid, Loads(arc.Entries), Array.Empty(Of Load)()).Concat(fresh1)))
        list.Add(New Stage("check", Loads(arc.Entries).Concat(fresh1)))
        If mayStartAnew AndAlso forPuts.Count + forDels.Count > 0 Then
            Dim fresh = AllInFolder(res, puts, dels)
            If fresh IsNot Nothing Then
                Dim all = Loads(res.Folder, fresh).ToList(), anew As New List(Of Stage) From {New Stage(key, all), New Stage(test, all), New Stage("check", all)}
                If JobMeter.Total(anew, _book) < JobMeter.Total(list, _book) Then Return (fresh, anew, True)
            End If
        End If
        Return (Nothing, list, everything)
    End Function

    ''' <summary>In a solid archive everything before a file must be unpacked too.</summary>
    ''' <summary>Rar.exe compares every file with every name of a list: thousands of them take longer than the unpacking. So no list when it is everything.</summary>
    Private Shared Function NamesOf(arc As ArchiveInfo, files As List(Of Entry)) As List(Of String)
        If arc.Kind = ArchiveKind.Rar AndAlso files.Count = arc.Entries.Where(Function(e) Not e.IsDir).Count() AndAlso
            Not arc.Entries.Any(Function(e) e.IsSpecial OrElse Not Paths.IsSafe(e.Rel)) Then Return Nothing
        Return files.Select(Function(e) e.Rel).ToList()
    End Function

    Private Shared Function UnpackStages(arc As ArchiveInfo, files As List(Of CompareItem)) As List(Of Stage)
        Return New List(Of Stage) From {New Stage(ReadKey("unpack", arc), Loads(If(arc.IsSolid AndAlso files.Count > 0, arc.Entries, files.Select(Function(i) i.InRar)))),
                                        New Stage("move", files.Select(Function(i) New Load(0, False)))}
    End Function

    ''' <summary>Seconds the job will probably take. Rough = this computer has not done such a job before.</summary>
    Public Function Forecast(res As CompareResult, dir As Direction, deleteExtra As Boolean, testAll As Boolean, level As Integer) As (Seconds As Double, Rough As Boolean)
        Dim plan = Chosen(res, dir, deleteExtra), stages As List(Of Stage)
        Dim puts = plan.Where(Function(p) p.What <> Act.Delete).Select(Function(p) p.Item).ToList()
        If dir = Direction.FolderToRar Then
            stages = Route(res, puts, plan.Where(Function(p) p.What = Act.Delete).Select(Function(p) p.Item).ToList(), PackingOf(res.Archive, res.Folder, res.Items, level).Level,
                           testAll, Not HardLink.Likely(res.Archive.FilePath), True).Stages
        Else
            stages = UnpackStages(res.Archive, puts.Where(Function(i) Not i.IsDir).ToList())
        End If
        Return (JobMeter.Total(stages, _book), stages.Any(Function(s) s.Files.Sum(Function(f) f.Size) > 20 * 1048576 AndAlso Not _book.Knows(s.Key)))
    End Function

    ''' <summary>All the work is done on a copy; the real RAR is swapped only after the copy was read back.</summary>
    Private Sub ToArchive(res As CompareResult, plan As List(Of (Item As CompareItem, What As Act)), password As String, testAll As Boolean, level As Integer,
                      ct As CancellationToken, report As Action(Of ProgressInfo), rep As SyncReport)
        Dim arc = res.Archive
        If arc.ReadOnlyReason <> "" Then Throw New SyncException(arc.ReadOnlyReason)
        If arc.AnyEncrypted AndAlso password = "" Then Throw New PasswordNeededException(False)
        If password <> "" AndAlso arc.Exists AndAlso Not arc.AnyEncrypted Then password = ""
        Dim home = Path.GetDirectoryName(arc.FilePath)
        Dim id = Guid.NewGuid().ToString("N").Substring(0, 8)
        Dim work = Path.Combine(home, Paths.TempMark & id & ArchiveTool.EndingOf(arc.Kind))
        Dim tool = _tools(arc.Kind)
        Dim full = Function(rel As String) If(res.Prefix = "", rel, res.Prefix & "\" & rel)

        Dim puts = plan.Where(Function(p) p.What <> Act.Delete).Select(Function(p) p.Item).ToList()
        Dim dels = plan.Where(Function(p) p.What = Act.Delete).Select(Function(p) p.Item).ToList()
        ' With "save identical files as references" one entry points to another. RAR doesn't notice when the other one changes,
        ' and the pointing file would silently get the wrong contents. Such sources stay as they are.
        Dim leaving As New HashSet(Of String)(puts.Concat(dels).Where(Function(i) i.InRar IsNot Nothing).Select(Function(i) i.InRar.Rel), StringComparer.OrdinalIgnoreCase)
        Dim needed As New HashSet(Of String)(arc.Entries.Where(Function(e) e.Target <> "" AndAlso Not leaving.Contains(e.Rel)).Select(Function(e) e.Target), StringComparer.OrdinalIgnoreCase)
        For Each i In puts.Concat(dels).Where(Function(x) Not x.IsDir AndAlso x.InRar IsNot Nothing AndAlso needed.Contains(x.InRar.Rel)).ToList()
            puts.Remove(i) : dels.Remove(i)
            rep.Problems.Add(i.Rel & T(": έμεινε ως έχει, γιατί ένα άλλο αρχείο μέσα στο ¤ στηρίζεται σε αυτό", ": was left as it is, because another file in the ¤ depends on it"))
        Next
        If puts.Count + dels.Count = 0 Then Return
        ' "d folder" would also delete what is inside it, so a folder goes only when nothing in it stays.
        Dim gone As New HashSet(Of String)(dels.Select(Function(d) full(d.InRar.Rel.Substring(If(res.Prefix = "", 0, res.Prefix.Length + 1)))), StringComparer.OrdinalIgnoreCase)
        Dim keepDirs As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
        For Each n In arc.Entries.Where(Function(e) Not gone.Contains(e.Rel)).Select(Function(e) e.Rel).Concat(puts.Select(Function(i) full(i.Rel)))
            Dim p = Paths.ParentOf(n)
            While p <> "" AndAlso keepDirs.Add(p) : p = Paths.ParentOf(p) : End While
        Next
        dels = dels.Where(Function(d) Not (d.IsDir AndAlso keepDirs.Contains(full(d.Rel)))).ToList()
        gone = New HashSet(Of String)(dels.Select(Function(d) d.InRar.Rel), StringComparer.OrdinalIgnoreCase)
        ' ZIP and 7z often don't name a folder, only the files in it. When its last file goes, the empty folder must be named.
        If arc.Kind <> ArchiveKind.Rar Then
            puts.AddRange(res.Items.Where(Function(i) i.IsDir AndAlso i.State = ItemState.Same AndAlso i.InRar Is Nothing AndAlso i.InFolder IsNot Nothing AndAlso Not keepDirs.Contains(full(i.Rel))))
        End If
        If puts.Count = 0 AndAlso arc.Entries.All(Function(e) gone.Contains(e.Rel)) Then
            Throw New SyncException(T("Έτσι θα άδειαζε όλο το ¤. Δεν πείραξα τίποτα.",
                                      "This would empty the whole ¤. Nothing was touched."))
        End If

        Dim how = PackingOf(arc, res.Folder, res.Items, level)
        CheckPassword(tool, arc, password, ct)
        ' A file that has changed since the comparison shows up at the end. Then it is done the other way, which leaves such files alone.
        If Not Write(res, puts, dels, gone, work, password, testAll, how, True, ct, report, rep) Then Write(res, puts, dels, gone, work, password, testAll, how, False, ct, report, rep)
    End Sub

    ''' <summary>Makes the new archive and puts it in place. False = started anew and a file that should stay as it was came out different.</summary>
    Private Function Write(res As CompareResult, puts As List(Of CompareItem), dels As List(Of CompareItem), gone As HashSet(Of String), work As String, password As String,
                           testAll As Boolean, how As Packing, mayStartAnew As Boolean, ct As CancellationToken, report As Action(Of ProgressInfo), rep As SyncReport) As Boolean
        Dim arc = res.Archive, tool = _tools(arc.Kind), home = Path.GetDirectoryName(arc.FilePath), since = Date.UtcNow
        Dim full = Function(rel As String) If(res.Prefix = "", rel, res.Prefix & "\" & rel)
        Try
            Dim way = Route(res, puts, dels, how.Level, testAll, False, mayStartAnew)
            Dim linked = arc.Exists AndAlso way.Fresh Is Nothing AndAlso HardLink.Create(work, arc.FilePath)
            Dim putBytes = puts.Sum(Function(i) i.InFolder.Size), size = If(arc.Exists, New FileInfo(arc.FilePath).Length, 0L)
            ' Each program writes a whole new file before it lets go of the one it had.
            NeedSpace(home, putBytes + size * If(way.Fresh IsNot Nothing OrElse (linked AndAlso (puts.Count = 0 OrElse dels.Count = 0)), 1, 2))
            If way.Fresh Is Nothing AndAlso arc.Exists AndAlso Not linked Then way = Route(res, puts, dels, how.Level, testAll, True, False)
            Dim meter As New JobMeter(way.Stages, _book, report) With {.Remaining = Function() tool.SecondsLeft}
            If way.Fresh IsNot Nothing Then
                how.Solid = True : how.Recovery = arc.HasRecovery : how.CommentFrom = arc.FilePath
                meter.Begin(arc.Kind.ToString() & how.Level, T("Συμπιέζω από την αρχή, εδώ είναι πιο γρήγορο…", "Compressing from the start, which is quicker here…"))
                Dim r = tool.Add(work, res.Folder, way.Fresh.Select(Function(i) i.InFolder.Rel).ToList(), res.Prefix, password, how, ct, Sub(p) meter.Advance(p))
                how.Solid = False : how.Recovery = False : how.CommentFrom = ""
                If r.Failed Then Throw New SyncException(T("Το πρόγραμμα συμπίεσης σταμάτησε. Το ¤ σου δεν άλλαξε", "The compression program stopped. Your ¤ was not changed") & tool.Explain(r))
            ElseIf arc.Exists AndAlso Not linked Then
                meter.Begin("copy", T("Ετοιμάζω αντίγραφο του αρχείου ¤…", "Making a copy of the ¤ file…"))
                CopyFile(arc.FilePath, work, ct, Sub(p) meter.Advance(p))
            End If
            how.Remove = If(tool.InOnePass, dels.Select(Function(d) d.InRar.Rel).ToList(), New List(Of String))
            If puts.Count + how.Remove.Count > 0 AndAlso way.Fresh Is Nothing Then
                meter.Begin(arc.Kind.ToString() & how.Level, T("Γράφω στο ¤…", "Writing to the ¤…"))
                Dim r = tool.Add(work, res.Folder, puts.Select(Function(i) i.InFolder.Rel).ToList(), res.Prefix, password, how, ct, Sub(p) meter.Advance(p))
                If r.Failed Then Throw New SyncException(T("Το πρόγραμμα συμπίεσης σταμάτησε. Το ¤ σου δεν άλλαξε", "The compression program stopped. Your ¤ was not changed") & tool.Explain(r))
            End If
            If dels.Count > how.Remove.Count AndAlso way.Fresh Is Nothing AndAlso File.Exists(work) Then
                meter.Begin(If(Repack(arc, dels).Count > 0, arc.Kind.ToString() & how.Level, "delete"), T("Διαγράφω από το ¤…", "Deleting from the ¤…"))
                Dim r = tool.Delete(work, dels.Select(Function(d) d.InRar.Rel).ToList(), password, ct, Sub(p) meter.Advance(p))
                If r.Failed Then Throw New SyncException(T("Το πρόγραμμα συμπίεσης σταμάτησε στη διαγραφή. Το ¤ σου δεν άλλαξε", "The compression program stopped while deleting. Your ¤ was not changed") & tool.Explain(r))
            End If
            ' The note is written into the file itself, so never while it can still be the original under its second name.
            ' Only a level that is certain is written down, not a guess about somebody else's ZIP.
            If arc.Kind = ArchiveKind.Zip AndAlso puts.Count > 0 AndAlso (how.Known OrElse Not arc.Exists) AndAlso File.Exists(work) AndAlso ArchiveTool.StampOf(work) <> arc.Stamp Then ZipNote.Write(work, ZipNote.Read(work), how.Level)
            If Not File.Exists(work) Then Throw New SyncException(T("Δεν μπόρεσα να διαβάσω κανένα από τα αρχεία. Το ¤ δεν άλλαξε.", "None of the files could be read. The ¤ was not changed."))
            Dim now = tool.List(work, password, ct)
            Dim written As New HashSet(Of String)(puts.Where(Function(i) Not i.IsDir).Select(Function(i) full(i.Rel)), StringComparer.OrdinalIgnoreCase)
            Dim names = now.Entries.Where(Function(e) Not e.IsDir AndAlso written.Contains(e.Rel)).Select(Function(e) e.Rel).ToList()
            If way.TestEverything OrElse (names.Count > 0 AndAlso Not tool.InOnePass) Then
                meter.Begin(ReadKey("test", arc, how.Level), T("Δοκιμάζω το νέο ¤…", "Testing the new ¤…"))
                Dim r = tool.Test(work, If(way.TestEverything, Nothing, names), password, ct, Sub(p) meter.Advance(p))
                If r.Failed OrElse r.Code <> 0 Then Throw New SyncException(T("Το νέο ¤ δεν πέρασε τη δοκιμή. Κράτησα το παλιό όπως ήταν", "The new ¤ failed the test. The old one was kept as it was") & tool.Explain(r))
            End If

            meter.Begin("check", T("Επιβεβαιώνω…", "Checking the result…"))
            meter.Finish()
            Dim have As New Dictionary(Of String, Entry)(StringComparer.OrdinalIgnoreCase), dirs As New HashSet(Of String)(StringComparer.OrdinalIgnoreCase)
            For Each e In now.Entries
                have(e.Rel) = e
                Dim p = If(e.IsDir, e.Rel, Paths.ParentOf(e.Rel))
                While p <> "" AndAlso dirs.Add(p) : p = Paths.ParentOf(p) : End While
            Next
            Dim touched As New HashSet(Of String)(puts.Select(Function(i) full(i.Rel)), StringComparer.OrdinalIgnoreCase)
            For Each e In arc.Entries
                Dim n As Entry = Nothing
                If gone.Contains(e.Rel) OrElse touched.Contains(e.Rel) Then Continue For
                If way.Fresh IsNot Nothing AndAlso Not e.IsDir AndAlso (Not have.TryGetValue(e.Rel, n) OrElse n.Size <> e.Size OrElse (n.Crc.HasValue AndAlso e.Crc.HasValue AndAlso n.Crc.Value <> e.Crc.Value)) Then Return False
                If Not (e.IsDir AndAlso dirs.Contains(e.Rel)) AndAlso (Not have.TryGetValue(e.Rel, n) OrElse n.Size <> e.Size) Then
                    Throw New SyncException(T($"Στο νέο ¤ λείπει το «{e.Rel}», που δεν έπρεπε να πειραχτεί. Κράτησα το παλιό όπως ήταν.",
                                              $"""{e.Rel}"" is missing from the new ¤ and should not have been touched. The old one was kept as it was."))
                End If
            Next
            For Each i In puts
                Dim n As Entry = Nothing
                If i.IsDir Then
                    ' 7-Zip names only empty folders. One with nothing ticked in it is simply not there.
                    If arc.Kind = ArchiveKind.Rar AndAlso Not dirs.Contains(full(i.Rel)) Then rep.Problems.Add(i.Rel & T(": δεν μπήκε στο ¤", ": was not added to the ¤"))
                ElseIf have.TryGetValue(full(i.Rel), n) AndAlso ((n.Size = i.InFolder.Size AndAlso SameTime(i.InFolder, n))) Then
                    If i.InRar Is Nothing Then rep.Added += 1 Else rep.Replaced += 1
                Else
                    rep.Problems.Add(i.Rel & T(": δεν διαβαζόταν, ίσως είναι ανοιχτό σε άλλο πρόγραμμα", ": could not be read, maybe it is open in another program"))
                End If
            Next
            For Each d In dels
                If have.ContainsKey(d.InRar.Rel) Then rep.Problems.Add(d.Rel & T(": δεν διαγράφηκε", ": was not deleted")) Else If Not d.IsDir Then rep.Deleted += 1
            Next
            If rep.Added + rep.Replaced + rep.Deleted = 0 AndAlso rep.Problems.Count > 0 Then Return True

            ct.ThrowIfCancellationRequested()
            SwapIn(arc, work, rep.Problems)
            Return True
        Finally
            Sweep(home, work, since)
        End Try
    End Function

    ''' <summary>Puts the finished copy in the place of the archive; the old one goes to the Recycle Bin.</summary>
    Private Sub SwapIn(arc As ArchiveInfo, work As String, problems As List(Of String))
        If ArchiveTool.StampOf(arc.FilePath) <> arc.Stamp Then Throw Changed(Path.GetFileName(arc.FilePath))
        If Not arc.Exists Then
            File.Move(work, arc.FilePath)
            Return
        End If
        Dim old = Path.Combine(Path.GetDirectoryName(arc.FilePath), Path.GetFileNameWithoutExtension(arc.FilePath) & " (" & T("πριν τις ", "before ") & Date.Now.ToString("yyyy-MM-dd HH-mm-ss") & ")" & Path.GetExtension(arc.FilePath))
        Try
            File.Move(arc.FilePath, old)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Throw New SyncException(T("Το ¤ είναι ανοιχτό σε άλλο πρόγραμμα (π.χ. στο WinRAR ή στο 7-Zip) και δεν άλλαξε. Κλείσε το και ξαναδοκίμασε.",
                                      "The ¤ is open in another program (e.g. WinRAR or 7-Zip) and was not changed. Close it and try again."))
        End Try
        Try
            File.Move(work, arc.FilePath)
        Catch
            File.Move(old, arc.FilePath)
            Throw
        End Try
        _recycle({old})
        If File.Exists(old) Then problems.Add(T("Το παλιό ¤ έμεινε δίπλα στο νέο: ", "The old ¤ was left next to the new one: ") & Path.GetFileName(old))
    End Sub

    ' ---------------------------------------------------------------- test

    ''' <summary>Reads every file inside the archive and compares it with its checksum. Changes nothing. Returns how many files are in it.</summary>
    Public Function TestArchive(file As String, password As String, ct As CancellationToken, report As Action(Of ProgressInfo)) As Integer
        If Not IO.File.Exists(file) Then Throw New SyncException(T("Το αρχείο ¤ δεν υπάρχει ακόμα.", "The ¤ file does not exist yet."))
        Dim kind = ArchiveTool.KindOf(file)
        If Not kind.HasValue Then Throw New SyncException(T("Αυτό το αρχείο δεν είναι RAR, ZIP, 7z ή .omni.", "This file is not a RAR, ZIP, 7z or .omni."))
        Lang.ArchiveName = ArchiveTool.KindName(kind)
        Dim tool = _tools(kind.Value), arc = tool.List(file, password, ct)
        If arc.AnyEncrypted AndAlso password = "" Then Throw New PasswordNeededException(False)
        Dim key = ReadKey("test", arc)
        Dim meter As New JobMeter({New Stage(key, Loads(arc.Entries))}, _book, report) With {.Remaining = Function() tool.SecondsLeft}
        meter.Begin(key, T("Δοκιμάζω το ¤…", "Testing the ¤…"))
        Dim r = tool.Test(file, Nothing, If(arc.AnyEncrypted, password, ""), ct, Sub(p) meter.Advance(p))
        If r.BadPassword Then Throw New PasswordNeededException(True)
        If r.Failed OrElse r.Code <> 0 Then Throw New SyncException(T("Το ¤ ΔΕΝ πέρασε τη δοκιμή", "The ¤ FAILED the test") & tool.Explain(r))
        meter.Finish()
        Return arc.Entries.Where(Function(e) Not e.IsDir).Count()
    End Function

    ' ---------------------------------------------------------------- everything again

    ''' <summary>Unpacks the whole archive and packs it again with another level. The old one is replaced only if the new one holds the same files.</summary>
    Public Function Recompress(arc As ArchiveInfo, level As Integer, password As String, ct As CancellationToken,
                               report As Action(Of ProgressInfo)) As (OldSize As Long, NewSize As Long, Problems As List(Of String))
        If Not arc.Exists Then Throw New SyncException(T("Το αρχείο ¤ δεν υπάρχει ακόμα.", "The ¤ file does not exist yet."))
        If arc.ReadOnlyReason <> "" Then Throw New SyncException(arc.ReadOnlyReason)
        If arc.AnyEncrypted AndAlso password = "" Then Throw New PasswordNeededException(False)
        If Not arc.AnyEncrypted Then password = ""
        If ArchiveTool.StampOf(arc.FilePath) <> arc.Stamp Then Throw Changed(Path.GetFileName(arc.FilePath))
        Dim odd = arc.Entries.FirstOrDefault(Function(e) e.IsSpecial OrElse Not Paths.IsSafe(e.Rel))
        If odd IsNot Nothing Then
            Throw New SyncException(T($"Το ¤ έχει μέσα κάτι που δεν μπορεί να ξαναγραφτεί ίδιο ({odd.Rel}). Δεν πείραξα τίποτα.",
                                      $"The ¤ holds something that can't be written again the same way ({odd.Rel}). Nothing was touched."))
        End If
        If arc.Entries.GroupBy(Function(e) e.Rel, StringComparer.OrdinalIgnoreCase).Any(Function(g) g.Count() > 1) Then
            Throw New SyncException(T("Το ¤ έχει αρχεία με το ίδιο όνομα και άλλα κεφαλαία, που στα Windows δεν χωράνε μαζί. Δεν πείραξα τίποτα.",
                                      "The ¤ has files whose names differ only in capitals, which Windows can't keep together. Nothing was touched."))
        End If
        Dim tool = _tools(arc.Kind), home = Path.GetDirectoryName(arc.FilePath), oldSize = New FileInfo(arc.FilePath).Length
        Dim id = Guid.NewGuid().ToString("N").Substring(0, 8), problems As New List(Of String)
        Dim work = Path.Combine(home, Paths.TempMark & id & ArchiveTool.EndingOf(arc.Kind))
        Dim stage = Path.Combine(home, Paths.TempMark & id & "-files")
        Dim files = arc.Entries.Where(Function(e) Not e.IsDir).ToList(), bytes = files.Sum(Function(e) e.Size)
        If files.Count = 0 Then Throw New SyncException(T("Το ¤ δεν έχει αρχεία μέσα.", "There are no files in the ¤."))
        Dim since = Date.UtcNow
        NeedSpace(home, bytes + oldSize)
        Dim how = PackingOf(arc, "", New List(Of CompareItem), level)
        how.Solid = arc.IsSolid : how.Recovery = arc.HasRecovery : how.CommentFrom = arc.FilePath
        Dim meter As New JobMeter(RecompressStages(arc, how.Level), _book, report) With {.Remaining = Function() tool.SecondsLeft}
        Try
            CheckPassword(tool, arc, password, ct)
            Directory.CreateDirectory(stage)
            File.SetAttributes(stage, FileAttributes.Hidden Or FileAttributes.Directory)
            meter.Begin(ReadKey("unpack", arc), T("Αποσυμπιέζω…", "Unpacking…"))
            Dim r = tool.Extract(arc.FilePath, NamesOf(arc, files), stage, password, ct, Sub(p) meter.Advance(p))
            If r.BadPassword Then Throw New PasswordNeededException(True)
            For Each e In files
                Dim f As New FileInfo(Paths.Under(stage, e.Rel))
                If Not f.Exists OrElse f.Length <> e.Size Then
                    Throw New SyncException(T($"Το «{e.Rel}» δεν βγήκε σωστά από το ¤, ίσως είναι χαλασμένο εκεί. Δεν πείραξα τίποτα.",
                                              $"""{e.Rel}"" did not come out of the ¤ correctly, maybe it is damaged there. Nothing was touched."))
                End If
            Next
            Dim dirs = arc.Entries.Where(Function(e) e.IsDir).OrderByDescending(Function(e) e.Rel.Length).ToList()
            For Each d In dirs : Directory.CreateDirectory(Paths.Under(stage, d.Rel)) : Next
            For Each d In dirs
                If d.TimeUtc.Year > 1980 Then Directory.SetLastWriteTimeUtc(Paths.Under(stage, d.Rel), d.TimeUtc)
            Next
            meter.Begin(arc.Kind.ToString() & how.Level, T("Συμπιέζω από την αρχή…", "Compressing again…"))
            r = tool.Add(work, stage, arc.Entries.Select(Function(e) e.Rel).ToList(), "", password, how, ct, Sub(p) meter.Advance(p))
            If r.Failed OrElse Not File.Exists(work) Then Throw New SyncException(T("Το πρόγραμμα συμπίεσης σταμάτησε. Το ¤ σου δεν άλλαξε", "The compression program stopped. Your ¤ was not changed") & tool.Explain(r))
            If arc.Kind = ArchiveKind.Zip Then ZipNote.Write(work, ZipNote.Read(arc.FilePath), how.Level)
            meter.Begin(ReadKey("test", arc, how.Level), T("Δοκιμάζω το νέο ¤…", "Testing the new ¤…"))
            r = tool.Test(work, Nothing, password, ct, Sub(p) meter.Advance(p))
            If r.Failed OrElse r.Code <> 0 Then Throw New SyncException(T("Το νέο ¤ δεν πέρασε τη δοκιμή. Κράτησα το παλιό όπως ήταν", "The new ¤ failed the test. The old one was kept as it was") & tool.Explain(r))
            meter.Begin("check", T("Επιβεβαιώνω…", "Checking the result…"))
            Dim have = tool.List(work, password, ct).Entries.Where(Function(e) Not e.IsDir).ToDictionary(Function(e) e.Rel, StringComparer.OrdinalIgnoreCase)
            meter.Finish()
            For Each e In files
                Dim n As Entry = Nothing
                If Not have.TryGetValue(e.Rel, n) OrElse n.Size <> e.Size OrElse (n.Crc.HasValue AndAlso e.Crc.HasValue AndAlso n.Crc.Value <> e.Crc.Value) Then
                    Throw New SyncException(T($"Το «{e.Rel}» δεν βγήκε ίδιο στο νέο ¤. Κράτησα το παλιό όπως ήταν.", $"""{e.Rel}"" is not the same in the new ¤. The old one was kept as it was."))
                End If
            Next
            ct.ThrowIfCancellationRequested()
            Dim newSize = New FileInfo(work).Length
            SwapIn(arc, work, problems)
            Return (oldSize, newSize, problems)
        Finally
            Sweep(home, work, since)
            RemoveFolder(stage, problems)
        End Try
    End Function

    Private Shared Function RecompressStages(arc As ArchiveInfo, level As Integer) As List(Of Stage)
        Dim all = Loads(arc.Entries).ToList()
        Return New List(Of Stage) From {New Stage(ReadKey("unpack", arc), all), New Stage(arc.Kind.ToString() & level, all), New Stage(ReadKey("test", arc, level), all), New Stage("check", all)}
    End Function

    Public Function ForecastRecompress(arc As ArchiveInfo, level As Integer) As (Seconds As Double, Rough As Boolean)
        Dim s = RecompressStages(arc, level)
        Return (JobMeter.Total(s, _book), s.Any(Function(x) x.Files.Sum(Function(f) f.Size) > 20 * 1048576 AndAlso Not _book.Knows(x.Key)))
    End Function

    Private Shared Sub RemoveFolder(folder As String, problems As List(Of String))
        For attempt = 1 To 8 ' an antivirus may still hold a file for a moment
            Try
                If Directory.Exists(folder) Then
                    For Each f In Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories) : File.SetAttributes(f, FileAttributes.Normal) : Next
                    Directory.Delete(folder, True)
                End If
                Exit For
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                If attempt < 8 Then Thread.Sleep(150) : Continue For
                problems.Add(T("Έμεινε ένας προσωρινός φάκελος: ", "A temporary folder was left: ") & Path.GetFileName(folder))
            End Try
        Next
    End Sub

    ''' <summary>Everything is unpacked to a side folder first; the user's files change only after that worked.</summary>
    Private Sub ToFolder(res As CompareResult, plan As List(Of (Item As CompareItem, What As Act)), password As String,
                         ct As CancellationToken, report As Action(Of ProgressInfo), rep As SyncReport)
        Dim arc = res.Archive
        If arc.AnyEncrypted AndAlso password = "" Then Throw New PasswordNeededException(False)
        If Not arc.AnyEncrypted Then password = ""
        Dim puts = plan.Where(Function(p) p.What <> Act.Delete).Select(Function(p) p.Item).ToList()
        Dim dels = plan.Where(Function(p) p.What = Act.Delete).Select(Function(p) p.Item).ToList()
        Dim files = puts.Where(Function(i) Not i.IsDir).ToList()
        Dim id = Guid.NewGuid().ToString("N").Substring(0, 8)
        Dim stage = Path.Combine(res.Folder, Paths.TempMark & id), tool = _tools(arc.Kind)
        Dim meter As New JobMeter(UnpackStages(arc, files), _book, report) With {.Remaining = Function() tool.SecondsLeft}
        NeedSpace(res.Folder, files.Sum(Function(i) i.InRar.Size))
        Try
            Dim ready As New List(Of CompareItem)
            If files.Count > 0 Then
                Directory.CreateDirectory(stage)
                File.SetAttributes(stage, FileAttributes.Hidden Or FileAttributes.Directory)
                meter.Begin(ReadKey("unpack", arc), T("Αποσυμπιέζω…", "Unpacking…"))
                Dim r = tool.Extract(arc.FilePath, NamesOf(arc, files.Select(Function(i) i.InRar).ToList()), stage, password, ct, Sub(p) meter.Advance(p))
                If r.BadPassword Then Throw New PasswordNeededException(True)
                If r.Failed Then
                    Throw New SyncException(T("Το πρόγραμμα συμπίεσης σταμάτησε. Ο φάκελός σου δεν άλλαξε", "The compression program stopped. Your folder was not changed") & tool.Explain(r))
                End If
                For Each i In files
                    Dim f As New FileInfo(Paths.Under(stage, i.InRar.Rel))
                    If f.Exists AndAlso f.Length = i.InRar.Size Then
                        ready.Add(i)
                    Else
                        rep.Problems.Add(i.Rel & T(": δεν βγήκε από το ¤, ίσως είναι χαλασμένο εκεί", ": did not come out of the ¤, maybe it is damaged there"))
                    End If
                Next
            End If
            ct.ThrowIfCancellationRequested()
            meter.Begin("move", T("Βάζω τα αρχεία στον φάκελο…", "Putting the files into the folder…"))
            Dim moved = 0
            report(New ProgressInfo With {.Text = T("Ενημερώνω τον φάκελο…", "Updating the folder…")})
            ' From here on there is no cancelling: the rest is quick and should not stop half way.
            Dim olds = ready.Where(Function(i) i.InFolder IsNot Nothing).Concat(dels.Where(Function(d) Not d.IsDir)).
                Select(Function(i) Paths.Under(res.Folder, i.InFolder.Rel)).ToList()
            If olds.Count > 0 Then _recycle(olds)
            For Each d In puts.Where(Function(i) i.IsDir)
                Try
                    Directory.CreateDirectory(Paths.Under(res.Folder, d.Rel))
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    rep.Problems.Add(d.Rel & ": " & ex.Message)
                End Try
            Next
            For Each i In ready
                Dim target = Paths.Under(res.Folder, If(i.InFolder?.Rel, i.Rel))
                Try
                    If File.Exists(target) Then
                        rep.Problems.Add(i.Rel & T(": το παλιό αρχείο δεν έφυγε, ίσως είναι ανοιχτό σε άλλο πρόγραμμα", ": the old file could not be removed, maybe it is open in another program"))
                        Continue For
                    End If
                    Directory.CreateDirectory(Path.GetDirectoryName(target))
                    File.Move(Paths.Under(stage, i.InRar.Rel), target)
                    If i.InFolder Is Nothing Then rep.Added += 1 Else rep.Replaced += 1
                    moved += 1
                    If moved Mod 100 = 0 Then meter.Advance(100.0 * moved / ready.Count)
                Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                    rep.Problems.Add(i.Rel & ": " & ex.Message)
                End Try
            Next
            For Each d In dels.OrderByDescending(Function(x) x.Rel.Length)
                Dim target = Paths.Under(res.Folder, d.Rel)
                If d.IsDir Then
                    Try
                        If Directory.Exists(target) AndAlso Not Directory.EnumerateFileSystemEntries(target).Any() Then Directory.Delete(target)
                    Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
                        rep.Problems.Add(d.Rel & ": " & ex.Message)
                    End Try
                ElseIf File.Exists(target) Then
                    rep.Problems.Add(d.Rel & T(": δεν διαγράφηκε", ": was not deleted"))
                Else
                    rep.Deleted += 1
                End If
            Next
            meter.Finish()
        Finally
            RemoveFolder(stage, rep.Problems)
        End Try
    End Sub

    Private Shared Sub CopyFile(src As String, dst As String, ct As CancellationToken, onPercent As Action(Of Integer))
        Try
            Using a As New FileStream(src, FileMode.Open, FileAccess.Read, FileShare.Read, 1, FileOptions.SequentialScan),
                  b As New FileStream(dst, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1)
                Dim buf(4 * 1024 * 1024 - 1) As Byte, done = 0L, total = Math.Max(1L, a.Length)
                Do
                    ct.ThrowIfCancellationRequested()
                    Dim n = a.Read(buf, 0, buf.Length)
                    If n = 0 Then Exit Do
                    b.Write(buf, 0, n)
                    done += n
                    onPercent(CInt(done * 100 \ total))
                Loop
            End Using
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Throw New SyncException(T("Δεν μπορώ να γράψω δίπλα στο ¤: ", "Can't write next to the ¤: ") & ex.Message)
        End Try
    End Sub
End Class

Public Module Fmt
    Public Function About(seconds As Double) As String
        Return If(seconds < 5, "", T("περίπου ", "about ")) & Time(seconds)
    End Function

    Public Function Time(seconds As Double) As String
        If seconds < 5 Then Return T("λίγα δευτερόλεπτα", "a few seconds")
        If seconds <= 55 Then Return Math.Ceiling(seconds / 5) * 5 & T(" δευτ.", " sec")
        Dim all = CLng(Math.Ceiling(seconds / 10)) * 10
        Dim h = all \ 3600, m = (all \ 60) Mod 60, rest = all Mod 60
        If h > 0 Then Return h & T(" ώρ. ", " h ") & m & T(" λεπ.", " min")
        Return m & T(" λεπ.", " min") & If(m < 10 AndAlso rest > 0, " " & rest & T(" δευτ.", " sec"), "")
    End Function

    ''' <summary>02:05 or 1:02:05</summary>
    Public Function Clock(seconds As Long) As String
        Return If(seconds >= 3600, (seconds \ 3600) & ":", "") & ((seconds \ 60) Mod 60).ToString("00") & ":" & (seconds Mod 60).ToString("00")
    End Function

    Public Function Size(n As Long) As String
        If n < 1024 Then Return n & " B"
        Dim u = {"KB", "MB", "GB", "TB"}, v = n / 1024.0, i = 0
        While v >= 1000 AndAlso i < 3 : v /= 1024 : i += 1 : End While
        Return v.ToString(If(v < 10, "0.0", "0"), Globalization.CultureInfo.GetCultureInfo(If(Lang.Greek, "el-GR", "en-US"))) & " " & u(i)
    End Function
End Module
