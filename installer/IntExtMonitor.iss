; Installer di InteX Sentinel (Inno Setup 6). Fino alla 0.19 l'app si chiamava Int/Ext Monitor: AppId, cartella e
; nomi tecnici (IntExtMonitor) restano gli stessi, così l'installer aggiorna la versione già installata.
; Copia l'eseguibile e le sue librerie native in Program Files ed esegue install.ps1, che registra il servizio
; e spiega ogni passo nel log. La disinstallazione esegue uninstall.ps1 (rimuove anche le regole firewall dell'app).

#ifndef AppVersion
  #define AppVersion "0.1.0"
#endif
#ifndef PublishDir
  #define PublishDir "..\publish"
#endif
; Installer firmato del driver PawnIO (https://pawnio.eu), scaricato e verificato (SHA-256) dalla CI.
#ifndef PawnIOSetup
  #define PawnIOSetup "..\deps\PawnIO_setup.exe"
#endif

[Setup]
AppId={{6E0B3B8B-6C0C-4E4B-9F0A-3D1C2B7A9E11}
AppName=InteX Sentinel
AppVersion={#AppVersion}
AppPublisher=InteX Sentinel
DefaultDirName={autopf}\IntExtMonitor
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=admin
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
MinVersion=10.0.19041
OutputDir=..\installer-output
OutputBaseFilename=InteXSentinel-Setup-{#AppVersion}
SetupIconFile=..\src\IntExt.App\Assets\app.ico
UninstallDisplayIcon={app}\IntExtMonitor.exe
Compression=lzma2
SolidCompression=yes
WizardStyle=modern
ShowLanguageDialog=no

; La lingua la sceglie Windows: italiano se Windows è in italiano, altrimenti inglese (la prima dell'elenco), come al primo
; avvio dell'app. Un aggiornamento resta nella lingua di prima, o in quella dell'app se parte da lì (/LANG).
; I nomi sono i codici di Languages.cs.
[Languages]
Name: "en"; MessagesFile: "compiler:Default.isl"
Name: "it"; MessagesFile: "compiler:Languages\Italian.isl"

[CustomMessages]
en.PawnIOTask=Install the PawnIO driver for CPU, motherboard and fan readings (signed third-party driver, remove it from Installed apps)
it.PawnIOTask=Installa il driver PawnIO per temperature CPU, scheda madre e ventole (driver firmato di terze parti, si rimuove da App installate)
en.SensorsGroup=Sensors:
it.SensorsGroup=Sensori:
en.InstallingPawnIO=Installing the PawnIO driver for the sensors...
it.InstallingPawnIO=Installo il driver PawnIO per i sensori...
en.RegisteringService=Registering the Windows service...
it.RegisteringService=Registro il servizio Windows...
en.StartApp=Start InteX Sentinel
it.StartApp=Avvia InteX Sentinel
en.InstalledFor=Installed for the Windows user %1: only this account can use the dashboard.
it.InstalledFor=Installato per l'utente di Windows %1: la dashboard si usa solo da questo account.

[Tasks]
; Facoltativo, spento di default: serve solo per temperature di CPU e scheda madre e per le ventole.
Name: "pawnio"; Description: "{cm:PawnIOTask}"; \
  GroupDescription: "{cm:SensorsGroup}"; Flags: unchecked; Check: not PawnIOInstalled

[Files]
Source: "{#PawnIOSetup}"; DestDir: "{tmp}"; DestName: "PawnIO_setup.exe"; Flags: deleteafterinstall; Tasks: pawnio
Source: "{#PublishDir}\IntExtMonitor.exe"; DestDir: "{app}"; Flags: ignoreversion
; Librerie native (grafica WPF, SQLite, ETW): accanto all'eseguibile, nella cartella protetta. Non vengono
; scompattate all'avvio in una cartella temporanea.
Source: "{#PublishDir}\*.dll"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\amd64\*.dll"; DestDir: "{app}\amd64"; Flags: ignoreversion
Source: "{#PublishDir}\install.ps1"; DestDir: "{app}"; Flags: ignoreversion
Source: "{#PublishDir}\uninstall.ps1"; DestDir: "{app}"; Flags: ignoreversion
; Licenze delle librerie e degli altri componenti di terzi.
Source: "{#PublishDir}\THIRD-PARTY-NOTICES.txt"; DestDir: "{app}"; Flags: ignoreversion

[Run]
Filename: "{tmp}\PawnIO_setup.exe"; Parameters: "-install -silent"; Tasks: pawnio; \
  StatusMsg: "{cm:InstallingPawnIO}"; Flags: waituntilterminated
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; \
  Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\install.ps1"" -SourceExe ""{app}\IntExtMonitor.exe""{code:AppUserSidArg}"; \
  StatusMsg: "{cm:RegisteringService}"; Flags: runhidden waituntilterminated
Filename: "{app}\IntExtMonitor.exe"; Description: "{cm:StartApp}"; \
  Flags: postinstall nowait skipifsilent runasoriginaluser

[UninstallDelete]
; Copia dell'installer dell'ultimo aggiornamento dall'app.
Type: filesandordirs; Name: "{app}\update"

[UninstallRun]
Filename: "{sys}\WindowsPowerShell\v1.0\powershell.exe"; \
  Parameters: "-NoProfile -ExecutionPolicy Bypass -File ""{app}\uninstall.ps1"" -KeepProgramFiles"; \
  RunOnceId: "IntExtMonitorUninstall"; Flags: runhidden waituntilterminated

[Code]
// Prima di copiare i file ferma app e servizio, altrimenti l'eseguibile in uso non si può sostituire.
function PawnIOInstalled(): Boolean;
begin
  Result := RegKeyExists(HKLM, 'SYSTEM\CurrentControlSet\Services\PawnIO');
end;

var
  UserSid: String;

// SID valido: S-1-5-21-… (account locale o Microsoft) o S-1-12-1-… (account aziendale Entra ID), solo cifre e trattini.
function IsUserSid(const S: String): Boolean;
var
  I: Integer;
begin
  Result := ((Pos('S-1-5-21-', S) = 1) or (Pos('S-1-12-1-', S) = 1)) and (Length(S) < 100);
  if Result then
    for I := 3 to Length(S) do
      if not (((S[I] >= '0') and (S[I] <= '9')) or (S[I] = '-')) then
      begin
        Result := False;
        Exit;
      end;
end;

// Chi userà l'app: dall'aggiornamento in-app arriva come /USERSID=…; altrimenti lo ricava install.ps1 dalla sessione di Windows
// (IntExtMonitor.exe --session-user). Fino alla 1.2.7 passava da un file in ProgramData, modificabile da altri account.
function FindUserSid(): String;
begin
  Result := ExpandConstant('{param:USERSID|}');
  if not IsUserSid(Result) then Result := '';
end;

// Argomento per install.ps1: " -UserSid S-1-…" oppure niente, così senza SID la riga di comando è quella di prima della 1.0.
function AppUserSidArg(Param: String): String;
begin
  if IsUserSid(UserSid) then Result := ' -UserSid ' + UserSid
  else Result := '';
end;

// Vero quando nessun processo sta più usando l'eseguibile installato: Windows non lascia aprire in scrittura un programma in esecuzione.
function ExeIsFree(): Boolean;
var
  Stream: TFileStream;
begin
  Result := True;
  if not FileExists(ExpandConstant('{app}\IntExtMonitor.exe')) then Exit;
  try
    Stream := TFileStream.Create(ExpandConstant('{app}\IntExtMonitor.exe'), fmOpenReadWrite or fmShareExclusive);
    Stream.Free;
  except
    Result := False;
  end;
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
var
  ResultCode, I: Integer;
begin
  UserSid := FindUserSid();
  // Il servizio è registrato con «riavvia dopo un crash» (5 secondi). Chiuderlo di forza mentre si sta ancora fermando per
  // Windows è un crash: ripartiva durante la copia dei file e IntExtMonitor.exe non si poteva più sostituire («DeleteFile
  // fallito; codice 5»). Quindi: via il riavvio automatico (install.ps1 lo rimette a fine installazione), poi «net stop»,
  // che a differenza di «sc stop» aspetta che il servizio sia fermo, e solo dopo si chiude l'app.
  Exec(ExpandConstant('{sys}\sc.exe'), 'failure IntExtMonitor reset= 0 actions= ""', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(ExpandConstant('{sys}\net.exe'), 'stop IntExtMonitor', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  Exec(ExpandConstant('{sys}\taskkill.exe'), '/F /IM IntExtMonitor.exe', '', SW_HIDE, ewWaitUntilTerminated, ResultCode);
  // Fino a 15 secondi perché Windows rilasci l'eseguibile; di solito è subito.
  for I := 1 to 30 do
  begin
    if ExeIsFree() then Break;
    Sleep(500);
  end;
  Result := '';
end;

// Utente registrato da install.ps1, letto da dove solo gli amministratori scrivono: riga di comando del servizio e profili.
function RegisteredUser(): String;
var
  ImagePath, Sid, Profile: String;
  P: Integer;
begin
  Result := '';
  if not RegQueryStringValue(HKLM, 'SYSTEM\CurrentControlSet\Services\IntExtMonitor', 'ImagePath', ImagePath) then Exit;
  P := Pos('--allowed-sid ', ImagePath);
  if P = 0 then Exit;
  Sid := Trim(Copy(ImagePath, P + 14, Length(ImagePath)));
  if not IsUserSid(Sid) then Exit;
  if RegQueryStringValue(HKLM, 'SOFTWARE\Microsoft\Windows NT\CurrentVersion\ProfileList\' + Sid, 'ProfileImagePath', Profile) then
    Result := ExtractFileName(Profile)
  else
    Result := Sid;
end;

// Ultima pagina: per chi è stata installata l'app, così un utente sbagliato si vede subito.
procedure CurPageChanged(CurPageID: Integer);
var
  UserName: String;
  UserLabel: TNewStaticText;
begin
  if CurPageID <> wpFinished then Exit;
  UserName := RegisteredUser();
  if UserName = '' then Exit;
  UserLabel := TNewStaticText.Create(WizardForm);
  UserLabel.Parent := WizardForm.FinishedPage;
  UserLabel.AutoSize := False;
  UserLabel.WordWrap := True;
  UserLabel.Left := WizardForm.FinishedLabel.Left;
  UserLabel.Width := WizardForm.FinishedLabel.Width;
  UserLabel.Height := ScaleY(42);
  UserLabel.Top := WizardForm.FinishedPage.ClientHeight - UserLabel.Height - ScaleY(8);
  UserLabel.Caption := FmtMessage(CustomMessage('InstalledFor'), [UserName]);
  UserLabel.BringToFront;
end;
