Imports System.IO
Imports System.Text
Imports System.Threading

''' <summary>RAR files, through WinRAR's own Rar.exe.</summary>
Public Class RarTool
    Inherits ArchiveTool

    ''' <summary>Does all the changes.</summary>
    Public ReadOnly Property Exe As String
    ''' <summary>A lone copy of Rar.exe. Without rar.lng next to it, its lists are always in English, whatever language WinRAR has.</summary>
    Public ReadOnly Property Lister As String
    Private Shared ReadOnly ListEncoding As New UnicodeEncoding(False, True)

    Public Sub New(exe As String, lister As String)
        Me.Exe = exe
        Me.Lister = lister
    End Sub

    Public Shared Function Create(rarExe As String, copyFolder As String) As RarTool
        If Not OperatingSystem.IsWindows() OrElse Not File.Exists(Path.Combine(Path.GetDirectoryName(rarExe), "rar.lng")) Then Return New RarTool(rarExe, rarExe)
        Try
            Dim src As New FileInfo(rarExe)
            Directory.CreateDirectory(copyFolder)
            Dim copy As New FileInfo(Path.Combine(copyFolder, "Rar.exe"))
            If Not copy.Exists OrElse copy.Length <> src.Length OrElse copy.LastWriteTimeUtc <> src.LastWriteTimeUtc Then File.Copy(src.FullName, copy.FullName, True)
            Return New RarTool(src.FullName, copy.FullName)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Throw New SyncException(T("Δεν μπόρεσα να ετοιμάσω το Rar.exe: ", "Could not prepare Rar.exe: ") & ex.Message)
        End Try
    End Function

    ''' <summary>Rar.exe reads its input in the Windows (ANSI) code page, e.g. 1253 on a Greek system.</summary>
    Private Shared ReadOnly InputEncoding As Encoding = FindInputEncoding()
    Private Shared Function FindInputEncoding() As Encoding
        If Not OperatingSystem.IsWindows() Then Return New UTF8Encoding(False)
        Dim e = CodePagesEncodingProvider.Instance.GetEncoding(0)
        Return If(e Is Nothing OrElse e.CodePage = 65001, New UTF8Encoding(False), e)
    End Function

    ''' <summary>
    ''' The password goes through standard input, so other programs can't read it from the command line.
    ''' One with letters outside the code page can only go through the command line.
    ''' </summary>
    Public Function Run(program As String, workDir As String, args As IEnumerable(Of String), password As String,
                        ct As CancellationToken, Optional onPercent As Action(Of Integer) = Nothing) As ToolRun
        Dim viaInput = password <> "" AndAlso InputEncoding.GetString(InputEncoding.GetBytes(password)) = password
        Dim r = Launch(program, workDir, args.Select(Function(a) If(password <> "" AndAlso Not viaInput AndAlso (a = "-p" OrElse a = "-hp"), a & password, a)),
                       If(viaInput, password, ""), InputEncoding, ct, onPercent)
        r.BadPassword = r.Code = 11
        ' 1 = warning, 6 = a file could not be opened, 10 = no files: the caller looks at what is really there.
        r.Failed = r.Code > 1 AndAlso r.Code <> 6 AndAlso r.Code <> 10
        Return r
    End Function

    ''' <summary>-p means "read it from standard input", -p- means "never ask".</summary>
    Private Shared Function PwSwitch(password As String) As String
        Return If(password = "", "-p-", "-p")
    End Function

    Public Overrides Function List(archive As String, password As String, ct As CancellationToken) As ArchiveInfo
        Dim r = Run(Lister, Path.GetDirectoryName(archive), {"lt", "-cfg-", "-scfr", "-c-", "-v", PwSwitch(password), "--", archive}, password, ct)
        If r.BadPassword Then Throw New PasswordNeededException(password <> "")
        If r.Code <> 0 AndAlso r.Code <> 10 Then Throw New SyncException(T("Το WinRAR δεν μπόρεσε να διαβάσει το ¤", "WinRAR could not read the ¤") & Explain(r))
        Dim info = RarListing.Parse(r.Output)
        If Not info.IsRar Then Throw New SyncException(T("Αυτό το αρχείο δεν είναι RAR.", "This file is not a RAR."))
        info.FilePath = archive
        info.Stamp = StampOf(archive)
        Return info
    End Function

    Public Overrides Function Add(archive As String, folder As String, names As IReadOnlyList(Of String), prefix As String, password As String,
                                  how As Packing, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Dim note = ""
        If how.CommentFrom <> "" Then
            note = Path.Combine(Path.GetTempPath(), Paths.TempMark & Guid.NewGuid().ToString("N").Substring(0, 8) & "-c.txt")
            Run(Exe, folder, {"cw", "-cfg-", "-scfr", "-scfc", "-idq", PwSwitch(password), "--", how.CommentFrom, note}, password, ct)
        End If
        Try
          Return WithList(names, ListEncoding,
            Function(f)
                Dim a As New List(Of String) From {"a", "-cfg-", "-scul", "-scfr", "-o+", "-r-", "-idc", "-m" & how.Level}
                If how.DictBytes > 32L * 1024 * 1024 Then a.Add("-md" & how.DictBytes \ (1024 * 1024) & "m")
                If password <> "" Then a.Add(If(how.HideNames, "-hp", "-p"))
                If prefix <> "" Then a.Add("-ap" & Paths.Native(prefix))
                If how.Solid Then a.Add("-s")
                If how.Recovery Then a.Add("-rr")
                If note <> "" AndAlso File.Exists(note) Then a.Add("-scfc") : a.Add("-z" & note)
                a.AddRange({"--", archive, "@" & f})
                Return Run(Exe, folder, a, password, ct, onPercent)
            End Function)
        Finally
            If note <> "" AndAlso File.Exists(note) Then File.Delete(note)
        End Try
    End Function

    Public Overrides Function Delete(archive As String, names As IReadOnlyList(Of String), password As String, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Return WithList(names, ListEncoding, Function(f) Run(Exe, Path.GetDirectoryName(archive),
            {"d", "-cfg-", "-scul", "-scfr", "-r-", "-idc", PwSwitch(password), "--", archive, "@" & f}, password, ct, onPercent))
    End Function

    Public Overrides Function Extract(archive As String, names As IReadOnlyList(Of String), dest As String, password As String,
                                      ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Dim a As New List(Of String) From {"x", "-cfg-", "-scul", "-scfr", "-o+", "-r-", "-idc", PwSwitch(password), "--", archive}
        Dim work = Function(more As String()) Run(Exe, Path.GetDirectoryName(archive), a.Concat(more).Append(dest & Path.DirectorySeparatorChar), password, ct, onPercent)
        Dim r = If(names Is Nothing, work({}), WithList(names, ListEncoding, Function(f) work({"@" & f})))
        If r.Code = 3 OrElse r.Code = 9 Then r.Failed = False ' some files are damaged or can't be named here, the rest came out
        Return r
    End Function

    Public Overrides Function Test(archive As String, only As IReadOnlyList(Of String), password As String, ct As CancellationToken, onPercent As Action(Of Integer)) As ToolRun
        Dim a As New List(Of String) From {"t", "-cfg-", "-scul", "-scfr", "-r-", "-idc", PwSwitch(password), "--", archive}
        Dim r = If(only Is Nothing, Run(Exe, Path.GetDirectoryName(archive), a, password, ct, onPercent),
                   WithList(only, ListEncoding, Function(f) Run(Exe, Path.GetDirectoryName(archive), a.Append("@" & f), password, ct, onPercent)))
        r.Failed = r.Code <> 0
        Return r
    End Function

    Public Overrides Function Explain(r As ToolRun) As String
        Dim why As String
        Select Case r.Code
            Case 3 : why = T("το αρχείο είναι χαλασμένο", "the file is damaged")
            Case 4 : why = T("το RAR είναι κλειδωμένο", "the RAR is locked")
            Case 5 : why = T("σφάλμα εγγραφής, ίσως δεν φτάνει ο χώρος", "write error, maybe the disk is full")
            Case 6 : why = T("δεν ανοίγει, ίσως το χρησιμοποιεί άλλο πρόγραμμα", "it can't be opened, maybe another program uses it")
            Case 8 : why = T("δεν φτάνει η μνήμη", "not enough memory")
            Case 9 : why = T("δεν μπορεί να δημιουργηθεί αρχείο εκεί", "a file can't be created there")
            Case 11 : why = T("λάθος κωδικός", "wrong password")
            Case Else : why = T("κωδικός ", "code ") & r.Code
        End Select
        Return " (" & why & ")."
    End Function
End Class
