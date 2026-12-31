Imports System.IO
Imports System.IO.Compression
Imports System.Net.Http
Imports System.Security.Cryptography
Imports System.Text.Json
Imports System.Threading.Tasks

Public Class UpdateInfo
    Public Property Version As Version
    Public Property Notes As String = ""
    Public Property ZipUrl As String = ""
    Public Property SumsUrl As String = ""
End Class

''' <summary>
''' Self-update from GitHub Releases. Always takes the portable zip by its exact name (never the installer), checks it
''' against SHA256SUMS.txt, then swaps the exe. The tools folder stays.
''' </summary>
Public Module Updater
    Private Const Repo As String = "polemarxos/PackTwin"
    Private Const ZipName As String = "PackTwin-win-x64.zip"
    Private Const ExeName As String = "PackTwin.exe"

    Public Property Pending As Boolean

    Private ReadOnly Property Fresh As String
        Get
            Return Path.Combine(AppContext.BaseDirectory, "update.new")
        End Get
    End Property

    Public Function Current() As Version
        Return GetType(Updater).Assembly.GetName().Version
    End Function

    Private Function Client() As HttpClient
        Dim c As New HttpClient With {.Timeout = TimeSpan.FromMinutes(10)}
        c.DefaultRequestHeaders.UserAgent.ParseAdd("PackTwin/" & Current().ToString(3))
        Return c
    End Function

    ''' <summary>The newer release, or Nothing.</summary>
    Public Async Function CheckAsync() As Task(Of UpdateInfo)
        Using c = Client()
            c.Timeout = TimeSpan.FromSeconds(20)
            Using r = Await c.GetAsync("https://api.github.com/repos/" & Repo & "/releases/latest")
                If r.StatusCode = System.Net.HttpStatusCode.NotFound Then Return Nothing ' no release yet
                r.EnsureSuccessStatusCode()
                Using doc = JsonDocument.Parse(Await r.Content.ReadAsStringAsync())
                    Dim root = doc.RootElement
                    Dim info As New UpdateInfo With {.Version = UpdateLogic.ParseVersion(root.GetProperty("tag_name").GetString()), .Notes = If(root.GetProperty("body").GetString(), "")}
                    Dim cut = info.Notes.IndexOf(vbLf & "---", StringComparison.Ordinal)
                    If cut > 0 Then info.Notes = info.Notes.Substring(0, cut)
                    info.Notes = info.Notes.Trim()
                    Dim prefix = "https://github.com/" & Repo & "/releases/download/"
                    For Each a In root.GetProperty("assets").EnumerateArray()
                        Dim name = a.GetProperty("name").GetString(), url = a.GetProperty("browser_download_url").GetString()
                        If Not url.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) Then Continue For
                        If name = ZipName Then info.ZipUrl = url
                        If name = "SHA256SUMS.txt" Then info.SumsUrl = url
                    Next
                    Return If(info.ZipUrl <> "" AndAlso info.SumsUrl <> "" AndAlso UpdateLogic.IsNewer(info.Version, Current()), info, Nothing)
                End Using
            End Using
        End Using
    End Function

    ''' <summary>Downloads the update next to the app. Finish puts it in place when the window has closed.</summary>
    Public Async Function DownloadAsync(info As UpdateInfo) As Task
        Using c = Client()
            Dim expected = UpdateLogic.HashFromSums(Await c.GetStringAsync(info.SumsUrl), ZipName)
            Dim data = Await c.GetByteArrayAsync(info.ZipUrl)
            If expected = "" OrElse Convert.ToHexString(SHA256.HashData(data)).ToLowerInvariant() <> expected Then
                Throw New InvalidDataException(T("Η ενημέρωση δεν πέρασε τον έλεγχο γνησιότητας.", "The update did not pass the checksum check."))
            End If
            If Directory.Exists(Fresh) Then Directory.Delete(Fresh, True)
            Await Task.Run(Sub()
                               Using z As New ZipArchive(New MemoryStream(data)) : z.ExtractToDirectory(Fresh) : End Using
                           End Sub)
        End Using
        If Not File.Exists(Path.Combine(Fresh, ExeName)) Then Throw New InvalidDataException("The update is not complete.")
        Pending = True
    End Function

    ''' <summary>Swaps the exe and starts the new version. A running exe can be renamed but not overwritten.</summary>
    Public Sub Finish()
        Dim exe = Environment.ProcessPath
        Try
            File.Move(exe, exe & ".old", True)
            File.Move(Path.Combine(Fresh, ExeName), exe)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            If Not File.Exists(exe) AndAlso File.Exists(exe & ".old") Then File.Move(exe & ".old", exe)
        End Try
        Diagnostics.Process.Start(New Diagnostics.ProcessStartInfo(exe) With {.UseShellExecute = False})?.Dispose()
    End Sub

    Public Sub RemoveOld()
        Try
            If File.Exists(Environment.ProcessPath & ".old") Then File.Delete(Environment.ProcessPath & ".old")
            If Directory.Exists(Fresh) Then Directory.Delete(Fresh, True)
        Catch ex As Exception When TypeOf ex Is IOException OrElse TypeOf ex Is UnauthorizedAccessException
            ' the old one is still closing: it is removed at the next start
        End Try
    End Sub
End Module
