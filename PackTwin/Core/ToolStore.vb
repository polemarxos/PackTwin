Imports System.IO
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Threading
Imports System.Threading.Tasks

''' <summary>
''' Gets 7-Zip and WinRAR's Rar.exe from their makers' own addresses and unpacks them into the tools folder. Nothing is installed.
''' The versions and their SHA-256 are fixed here, so a changed or broken download is never run.
''' </summary>
Public Class ToolStore
    Public ReadOnly Property Folder As String

    Private Const SevenBase As String = "https://github.com/ip7z/7zip/releases/download/26.07/"
    Private Shared ReadOnly SmallSeven As (Url As String, Hash As String) = (SevenBase & "7zr.exe", "62eaefc9b69b9e9946438f552ba465521988c10611ed5e703e6bbb15747f2beb")
    Private Shared ReadOnly Seven As (Url As String, Hash As String) = (SevenBase & "7z2607-x64.exe", "8e060d5a418d7f546bfe731676c8eccf7955f529f17b15a33bf4059200c37e49")
    Private Shared ReadOnly WinRarFile As (Url As String, Hash As String) = ("https://www.rarlab.com/rar/winrar-x64-730.exe", "fd96b506f92e06f5875734f7804ac8352058b892e547f6809f5c9946b83730b5")

    ''' <summary>The engine of .omni from OmniArchiver's own repository, version 0.8.0. OmniEngine.vb belongs to it: change both together.</summary>
    Private Shared ReadOnly OmniFile As (Url As String, Hash As String) = ("https://raw.githubusercontent.com/polemarxos/OmniArchiver/ab8f747f077d69d997d27443170a29dc4f38eca3/installer/bin/engine.dll", "73f2eaf4c58a64bdd741f08c8aeb037757254e7d837bcbec6e7e3151ff2a767f")

    Public Sub New(folder As String)
        Me.Folder = folder
    End Sub

    ''' <summary>tools next to the program; if Windows doesn't allow writing there, a tools folder in the user's own data.</summary>
    Public Shared Function Locate(programFolder As String, userFolder As String) As ToolStore
        Dim beside = Path.Combine(programFolder, "tools")
        Try
            Directory.CreateDirectory(beside)
            Dim probe = Path.Combine(beside, ".write-" & Guid.NewGuid().ToString("N"))
            File.WriteAllText(probe, "") : File.Delete(probe)
            Return New ToolStore(beside)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Return New ToolStore(Path.Combine(userFolder, "tools"))
        End Try
    End Function

    Public ReadOnly Property SevenExe As String
        Get
            Return Path.Combine(Folder, "7zip", "7z.exe")
        End Get
    End Property
    Public ReadOnly Property RarExe As String
        Get
            Return Path.Combine(Folder, "winrar", "Rar.exe")
        End Get
    End Property

    Public Sub GetSeven(ct As CancellationToken, report As Action(Of ProgressInfo))
        If File.Exists(SevenExe) AndAlso File.Exists(Path.Combine(Folder, "7zip", "7z.dll")) Then Return
        InTemp(Sub(tmp)
                   Dim small = Path.Combine(tmp, "7zr.exe"), full = Path.Combine(tmp, "7z-full.exe"), out = Path.Combine(tmp, "out")
                   Download(SmallSeven, small, "7-Zip", ct, report)
                   Download(Seven, full, "7-Zip", ct, report)
                   Unpack(small, full, out, {"7z.exe", "7z.dll", "License.txt"}, ct)
                   Install(out, Path.Combine(Folder, "7zip"))
               End Sub)
    End Sub

    Public Sub GetRar(ct As CancellationToken, report As Action(Of ProgressInfo))
        If File.Exists(RarExe) Then Return
        GetSeven(ct, report)
        InTemp(Sub(tmp)
                   Dim full = Path.Combine(tmp, "winrar.exe"), out = Path.Combine(tmp, "out")
                   Download(WinRarFile, full, "WinRAR", ct, report)
                   Unpack(SevenExe, full, out, {"Rar.exe", "License.txt", "Rar.txt"}, ct)
                   Install(out, Path.Combine(Folder, "winrar"))
               End Sub)
    End Sub

    Public ReadOnly Property OmniDll As String
        Get
            Return Path.Combine(Folder, "omni", "engine.dll")
        End Get
    End Property

    ''' <summary>The format still changes, so an engine of another version is replaced.</summary>
    Public Sub GetOmni(ct As CancellationToken, report As Action(Of ProgressInfo))
        If _omniChecked Then Return
        If Not File.Exists(OmniDll) OrElse HashOf(OmniDll) <> OmniFile.Hash Then
            InTemp(Sub(tmp)
                       Dim out = Path.Combine(tmp, "out")
                       Directory.CreateDirectory(out)
                       Download(OmniFile, Path.Combine(out, "engine.dll"), T("τη μηχανή του OmniArchiver", "OmniArchiver's engine"), ct, report)
                       Install(out, Path.Combine(Folder, "omni"))
                   End Sub)
        End If
        _omniChecked = True
    End Sub
    Private _omniChecked As Boolean

    Private Shared Function HashOf(file As String) As String
        Using fs = IO.File.OpenRead(file) : Return Convert.ToHexStringLower(SHA256.HashData(fs)) : End Using
    End Function

    Private Sub InTemp(work As Action(Of String))
        Dim tmp = Path.Combine(Folder, ".download-" & Guid.NewGuid().ToString("N").Substring(0, 8))
        Try
            Directory.CreateDirectory(tmp)
            work(tmp)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            Throw New SyncException(T("Δεν μπόρεσα να γράψω στον φάκελο tools: ", "Could not write to the tools folder: ") & ex.Message)
        Finally
            Try
                If Directory.Exists(tmp) Then Directory.Delete(tmp, True)
            Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            End Try
        End Try
    End Sub

    Private Shared Sub Install(from As String, target As String)
        Directory.CreateDirectory(target)
        For Each f In Directory.GetFiles(from) : File.Move(f, Path.Combine(target, Path.GetFileName(f)), True) : Next
    End Sub

    Private Shared Sub Unpack(program As String, archive As String, out As String, names As String(), ct As CancellationToken)
        Dim psi As New Diagnostics.ProcessStartInfo(program) With {.UseShellExecute = False, .CreateNoWindow = True, .RedirectStandardOutput = True, .RedirectStandardError = True, .RedirectStandardInput = True}
        For Each a In {"x", "-y", "-o" & out, "--", archive}.Concat(names) : psi.ArgumentList.Add(a) : Next
        Using p = Diagnostics.Process.Start(psi)
            p.StandardInput.Close()
            Dim err = p.StandardError.ReadToEndAsync()
            p.StandardOutput.ReadToEnd()
            p.WaitForExit()
            ct.ThrowIfCancellationRequested()
            If p.ExitCode <> 0 OrElse names.Any(Function(n) Not File.Exists(Path.Combine(out, n))) Then
                Throw New SyncException(T("Δεν άνοιξε το αρχείο που κατέβηκε. Δοκίμασε ξανά.", "The downloaded file could not be unpacked. Try again."))
            End If
        End Using
    End Sub

    Private Shared Sub Download(what As (Url As String, Hash As String), target As String, name As String, ct As CancellationToken, report As Action(Of ProgressInfo))
        Dim text = T("Κατεβάζω: ", "Downloading ") & name & "…", problem = ""
        For attempt = 1 To 3
            Try
                Using http As New HttpClient() With {.Timeout = TimeSpan.FromSeconds(60)}
                    http.DefaultRequestHeaders.UserAgent.ParseAdd("PackTwin")
                    Using r = http.Send(New HttpRequestMessage(HttpMethod.Get, what.Url), HttpCompletionOption.ResponseHeadersRead, ct)
                        r.EnsureSuccessStatusCode()
                        Dim total = r.Content.Headers.ContentLength.GetValueOrDefault(0), done = 0L, clock = Diagnostics.Stopwatch.StartNew()
                        Using src = r.Content.ReadAsStream(ct), dst = File.Create(target)
                            Dim buf(65535) As Byte
                            Do
                                Dim n = src.ReadAsync(buf, 0, buf.Length, ct).WaitAsync(TimeSpan.FromSeconds(30), ct).GetAwaiter().GetResult()
                                If n = 0 Then Exit Do
                                dst.Write(buf, 0, n)
                                done += n
                                report(New ProgressInfo With {.Text = text, .Percent = If(total > 0, Math.Min(100, done * 100.0 / total), -1),
                                    .SecondsLeft = If(total > 0 AndAlso clock.Elapsed.TotalSeconds > 1, clock.Elapsed.TotalSeconds * (total - done) / done, -1)})
                            Loop
                        End Using
                    End Using
                End Using
                If HashOf(target) = what.Hash Then Return
                problem = T("το αρχείο δεν είναι αυτό που περίμενα", "the file is not the expected one")
            Catch ex As OperationCanceledException When ct.IsCancellationRequested
                Throw
            Catch ex As Exception When TypeOf ex Is HttpRequestException OrElse TypeOf ex Is IOException OrElse TypeOf ex Is TimeoutException OrElse TypeOf ex Is OperationCanceledException
                problem = ex.Message
            End Try
            ct.WaitHandle.WaitOne(1500 * attempt)
            ct.ThrowIfCancellationRequested()
        Next
        Throw New SyncException(T($"Δεν κατέβηκε: {name} ({problem}). Έλεγξε τη σύνδεση στο Internet και ξαναδοκίμασε.", $"{name} could not be downloaded ({problem}). Check the Internet connection and try again."))
    End Sub
End Class
