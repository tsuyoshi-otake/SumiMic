; Built in a clean temporary directory by scripts/setup.py.
Target amd64-unicode
Unicode true
ManifestSupportedOS all
RequestExecutionLevel user
SetCompressor zlib
CRCCheck force
!include "MUI2.nsh"
!include "nsDialogs.nsh"
!include "WinVer.nsh"
!include "FileFunc.nsh"
!include "payload.nsh"
!include "StrFunc.nsh"
${StrLoc}
${StrCase}
!define SETTINGS "Software\SumiMic"
; Configuration suggestion for private tests only. Never set an ID in silent mode.
!define TEST_VID "1209"
!define TEST_PID "000F"

!define ARP "Software\Microsoft\Windows\CurrentVersion\Uninstall\SumiMic"
!define MUI_ICON "App.ico"
!define MUI_UNICON "App.ico"
Name "SumiMic"
BrandingText "SumiMic  ${VERSION}"
Caption "SumiMic ${VERSION} セットアップ"
OutFile "SumiMic-Setup.exe"
InstallDir "$LOCALAPPDATA\Programs\SumiMic"
VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "SumiMic"
VIAddVersionKey "FileDescription" "SumiMic Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "SumiMic contributors"
ShowInstDetails nevershow

Var Mode
Var Radio
Var Summary
Var StatusCode
Var Bold
Var Launch
Var Upgrade
Var Background
Var VoiceResult
Var UsbVid
Var UsbPid
Var VidEdit
Var PidEdit
Var TestConsent
Var ValidId
Page custom SelectMode ModeSelected
Page custom ConfigureId IdSelected
!insertmacro MUI_PAGE_INSTFILES
Page custom FinishDisplay FinishLeave
!define MUI_UNCONFIRMPAGE_TEXT_TOP "SumiMic 本体と保存した声、設定をこのユーザーから削除します。USBip は他のアプリでも使えるため残ります。不要な場合は Windows の「インストールされているアプリ」から別途削除できます。"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Japanese"

!macro CheckClosed
  IfFileExists "$INSTDIR\SumiMic.exe" 0 closed
  ClearErrors
  FileOpen $0 "$INSTDIR\SumiMic.exe" a
  IfErrors 0 canWrite
  MessageBox MB_ICONEXCLAMATION|MB_OK "タスクトレイの SumiMic を右クリックし「終了」を選んでからもう一度お試しください。" /SD IDOK
  SetErrorLevel 32
  Abort
  canWrite:
  FileClose $0
  closed:
!macroend

Function .onInit
  SetShellVarContext current
  SetRegView 64
  StrCpy $INSTDIR "$LOCALAPPDATA\Programs\SumiMic"
  SetAutoClose true
  ; Only ModeSelected can enable USBip. Silent /S skips the choice page.
  StrCpy $Mode "app"
  ${IfNot} ${AtLeastBuild} 18362
    MessageBox MB_ICONEXCLAMATION|MB_OK "Windows 10 バージョン 1903 以降の x64 環境が必要です。" /SD IDOK
    SetErrorLevel 1150
    Abort
  ${EndIf}
  ; An in-app update exits SumiMic immediately after starting setup.
  ; Let the process release its executable before the normal lock check.
  ${If} ${Silent}
    ${GetParameters} $0
    ClearErrors
    ${GetOptions} $0 "/UPDATE" $1
    ${IfNot} ${Errors}
      StrCpy $Upgrade 1
      ClearErrors
      ${GetOptions} $0 "/TRAY" $1
      ${IfNot} ${Errors}
        StrCpy $Background 1
      ${EndIf}
      StrCpy $2 0
      ${Do}
        Sleep 250
        ClearErrors
        FileOpen $1 "$INSTDIR\SumiMic.exe" a
        ${IfNot} ${Errors}
          FileClose $1
          ${ExitDo}
        ${EndIf}
        IntOp $2 $2 + 1
      ${LoopWhile} $2 < 60
    ${EndIf}
  ${EndIf}
  !insertmacro CheckClosed
  ReadRegStr $0 HKCU "${SETTINGS}" "UsbId"
  StrLen $1 $0
  StrCpy $2 $0 1 4
  StrCpy $UsbVid $0 4
  StrCpy $UsbPid $0 4 5
  ${If} $1 == 9
  ${AndIf} $2 == ":"
    Call ValidateId
  ${EndIf}
  ${If} $ValidId != 1
    StrCpy $UsbVid "${TEST_VID}"
    StrCpy $UsbPid "${TEST_PID}"
  ${EndIf}
  CreateFont $Bold "$(^Font)" "$(^FontSize)" 700
FunctionEnd

Function SelectMode
  !insertmacro MUI_HEADER_TEXT "インストールする機能を選択" "最後に声を登録できます。録音はボタンを押すまで始まりません。"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateRadioButton} 0 0 100% 14u "SumiMic と仮想マイクを設定する（USBip・Teams / Discord 用）"
  Pop $Radio
  SendMessage $Radio ${WM_SETFONT} $Bold 1
  ${NSD_Check} $Radio
  ${If} ${FileExists} "$PROGRAMFILES64\USBip\usbip.exe"
    ${NSD_CreateLabel} 11u 16u 96% 34u "既存の USBip を使用します。次の画面で仮想マイクの USB ID を設定します。"
    Pop $0
  ${Else}
    ${NSD_CreateLabel} 11u 16u 96% 34u "次の画面で USB ID を設定します。USBip と Visual C++ ランタイムの導入時は管理者の承認と発行元 Cloudyne Systems (Scheibling Consulting AB) を確認してください。"
    Pop $0
    ${NSD_CreateLabel} 0 90u 100% 38u "USBip の導入中は USB 3.0 ハブが再起動し、機器が一時的に切れます。先に転送・通話・録音を終え、復元ポイントを作成してください。Windows の自動再起動は行いません。"
    Pop $0
    SetCtlColors $0 884700 transparent
  ${EndIf}
  ${NSD_CreateRadioButton} 0 53u 100% 14u "SumiMic 本体のみ（試聴・導入済みの VB-CABLE 用）"
  Pop $0
  SendMessage $0 ${WM_SETFONT} $Bold 1
  ${NSD_CreateLabel} 11u 69u 96% 18u "管理者権限は不要です。後から仮想マイクを追加できます。"
  Pop $0
  ${NSD_CreateLabel} 0 130u 100% 11u "インストール先　$INSTDIR"
  Pop $0
  nsDialogs::Show
FunctionEnd

Function ModeSelected
  ${NSD_GetState} $Radio $0
  ${If} $0 == ${BST_CHECKED}
    StrCpy $Mode "mic"
  ${Else}
    StrCpy $Mode "app"
  ${EndIf}
FunctionEnd

; Use the same strict, four-digit hex format as UsbIdentity.Parse.
Function ValidateId
  StrCpy $ValidId 0
  StrLen $0 $UsbVid
  StrLen $1 $UsbPid
  ${If} $0 != 4
  ${OrIf} $1 != 4
  ${OrIf} $UsbVid == "0000"
  ${OrIf} $UsbVid == "FFFF"
    Return
  ${EndIf}
  StrCpy $0 "$UsbVid$UsbPid"
  StrCpy $1 0
  ${DoWhile} $1 < 8
    StrCpy $2 $0 1 $1
    ${StrLoc} $3 "0123456789ABCDEFabcdef" $2 ">"
    StrCmp $3 "" invalidId
    IntOp $1 $1 + 1
  ${Loop}
  ${StrCase} $UsbVid "$UsbVid" "U"
  ${StrCase} $UsbPid "$UsbPid" "U"
  StrCpy $ValidId 1
  invalidId:
FunctionEnd

Function ConfigureId
  ${If} $Mode == "app"
    Abort
  ${EndIf}
  !insertmacro MUI_HEADER_TEXT "仮想マイクの USB ID" "このユーザー用に保存します。再インストール時は前回の値を表示します。"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    SetErrorLevel 1603
    Quit
  ${EndIf}
  ${NSD_CreateLabel} 0 0 100% 17u "VID と PID をそれぞれ 4 桁の 16 進数で指定してください。"
  Pop $0
  ${NSD_CreateLabel} 0 22u 42% 13u "ベンダー ID（VID）"
  Pop $0
  ${NSD_CreateText} 0 37u 43% 15u "$UsbVid"
  Pop $VidEdit
  ${NSD_CreateLabel} 50% 22u 46% 13u "製品 ID（PID）"
  Pop $0
  ${NSD_CreateText} 50% 37u 43% 15u "$UsbPid"
  Pop $PidEdit
  ${NSD_CreateLabel} 0 62u 100% 38u "初期値 ${TEST_VID}:${TEST_PID} は pid.codes の個人テスト専用の共有 ID です。他の機器と重複する可能性があります。配布・販売用には使用できません。"
  Pop $0
  SetCtlColors $0 884700 transparent
  ${NSD_CreateCheckbox} 0 107u 100% 15u "共有 ID をこの PC での個人テストに限って使います"
  Pop $TestConsent
  ${NSD_CreateLabel} 0 128u 100% 13u "別の ID には、使用権のある値を入力してください。"
  Pop $0
  ${NSD_OnChange} $VidEdit OnIdEdit
  ${NSD_OnChange} $PidEdit OnIdEdit
  Call RefreshConsent
  nsDialogs::Show
FunctionEnd

Function OnIdEdit
  Pop $0
  Call RefreshConsent
FunctionEnd

Function RefreshConsent
  ${NSD_GetText} $VidEdit $UsbVid
  ${NSD_GetText} $PidEdit $UsbPid
  ${NSD_Uncheck} $TestConsent
  ${If} $UsbVid == "${TEST_VID}"
  ${AndIf} $UsbPid == "${TEST_PID}"
    EnableWindow $TestConsent 1
  ${Else}
    EnableWindow $TestConsent 0
  ${EndIf}
FunctionEnd

Function IdSelected
  ${If} $Mode == "app"
    Return
  ${EndIf}
  ${NSD_GetText} $VidEdit $UsbVid
  ${NSD_GetText} $PidEdit $UsbPid
  Call ValidateId
  ${If} $ValidId != 1
    MessageBox MB_ICONEXCLAMATION|MB_OK "各欄には半角の 0～9、A～F を4桁入力してください。VID の 0000 と FFFF は使用できません。"
    Abort
  ${EndIf}
  ${If} $UsbVid == "${TEST_VID}"
  ${AndIf} $UsbPid == "${TEST_PID}"
    ${NSD_GetState} $TestConsent $0
    ${If} $0 != ${BST_CHECKED}
      MessageBox MB_ICONEXCLAMATION|MB_OK "共有 ID を使う場合は個人テスト用のチェックを入れてください。"
      Abort
    ${EndIf}
  ${EndIf}
FunctionEnd

Section "SumiMic"
  SetOverwrite on
  !insertmacro InstallPayload
  SetOutPath "$INSTDIR"
  ; Retire only the two files shipped by the v0.7.6 installer.
  ReadRegStr $0 HKCU "${ARP}" "DisplayVersion"
  ${If} $0 == "0.7.6"
    Delete "$INSTDIR\models\sepformer_int8.ort"
    Delete "$INSTDIR\models\camplus.ort"
  ${EndIf}
  ClearErrors
  ReadRegDWORD $0 HKCU "${SETTINGS}" "VoiceSeparation"
  ${IfNot} ${Errors}
  ${AndIf} $0 == 3
    WriteRegDWORD HKCU "${SETTINGS}" "VoiceSeparation" 2
  ${EndIf}
  ClearErrors
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\SumiMic.lnk" "$INSTDIR\SumiMic.exe"
  ${If} $Upgrade != 1
    CreateShortcut "$DESKTOP\SumiMic.lnk" "$INSTDIR\SumiMic.exe"
  ${EndIf}
  WriteRegStr HKCU "${ARP}" "DisplayName" "SumiMic"
  WriteRegStr HKCU "${ARP}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\SumiMic.exe"
  WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${ARP}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${ARP}" "EstimatedSize" ${SIZE_KIB}
  WriteRegDWORD HKCU "${ARP}" "NoModify" 1
  WriteRegDWORD HKCU "${ARP}" "NoRepair" 1

  ${If} $Mode == "mic"
    ClearErrors
    WriteRegStr HKCU "${SETTINGS}" "UsbId" "$UsbVid:$UsbPid"
    ${If} ${Errors}
      MessageBox MB_ICONEXCLAMATION|MB_OK "USB ID を保存できませんでした。SumiMic の「接続手順」から設定してください。"
      SetErrorLevel 1603
      Abort
    ${EndIf}
    ${If} ${FileExists} "$PROGRAMFILES64\USBip\usbip.exe"
      StrCpy $Mode "existing"
    ${EndIf}
  ${EndIf}
  StrCpy $StatusCode 0
  ${If} $Mode == "app"
    StrCpy $Summary "本体のみを導入しました。スタートメニューから SumiMic を開き、ヘッドホンで処理後の声を確認できます。仮想マイクは後から追加できます。"
  ${Else}
    ${If} $Mode == "mic"
      DetailPrint "USBip の署名元は Cloudyne Systems (Scheibling Consulting AB) です。"
      DetailPrint "仮想マイクを準備しています。管理者の承認を確認してください。"
      ClearErrors
      ExecWait '"$INSTDIR\SumiMic.exe" --install-microphone' $StatusCode
      ${If} ${Errors}
        StrCpy $StatusCode 1603
      ${EndIf}
    ${EndIf}
    ${If} $StatusCode == 0
      StrCpy $Summary "USBip クライアントを確認しました。SumiMic を開き、Teams / Discord のマイクに SumiMic を選びます。「送信を開始」まで無音です。"
    ${ElseIf} $StatusCode == 3010
      StrCpy $Summary "仮想マイクを使うには Windows の再起動が必要です。作業を保存し、再起動後に SumiMic を開いてください。"
    ${ElseIf} $StatusCode == 1223
      StrCpy $Summary "仮想マイクの追加をキャンセルしました。本体は使えます。SumiMic の「仮想マイクの準備」から再試行できます。"
    ${ElseIf} $StatusCode == 1638
      StrCpy $Summary "既存の USBip は変更していません。標準の場所に USBip クライアントがあるか確認してください。"
    ${ElseIf} $StatusCode == 13
      StrCpy $Summary "USBip のファイルを確認できず、仮想マイクの追加を中止しました。入手元と SHA-256 を確認してください。"
    ${Else}
      StrCpy $Summary "仮想マイクの追加を確認できませんでした（$StatusCode）。本体の試聴は使えます。「仮想マイクの準備」から再試行できます。"
    ${EndIf}
  ${EndIf}
  ${If} $Upgrade == 1
    ${If} $Background == 1
      Exec '"$INSTDIR\SumiMic.exe" --tray'
    ${Else}
      Exec '"$INSTDIR\SumiMic.exe"'
    ${EndIf}
  ${ElseIfNot} ${Silent}
    ; Setup-only mode has no route to a live call. Skip preserves any prior profile.
    DetailPrint "声の登録画面を開いています。"
    HideWindow
    ClearErrors
    ExecWait '"$INSTDIR\SumiMic.exe" --setup-voice' $VoiceResult
    ${If} ${Errors}
      StrCpy $VoiceResult 1
    ${EndIf}
    BringToFront
  ${EndIf}
SectionEnd

Function FinishDisplay
  !insertmacro MUI_HEADER_TEXT "SumiMic 本体のインストールが完了しました" "デスクトップとスタートメニューから SumiMic を開けます。"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateLabel} 0 3u 100% 43u "$Summary"
  Pop $0
  SendMessage $0 ${WM_SETFONT} $Bold 1
  ${If} $VoiceResult == 0
    StrCpy $1 "声を保存しました。「自分の声だけを残す」で使えます。"
  ${ElseIf} $VoiceResult == 2
    StrCpy $1 "声の登録は変更していません。後からアプリで登録できます。"
  ${Else}
    StrCpy $1 "声の登録画面を終了しました。アプリで登録を確認してください。"
  ${EndIf}
  ${NSD_CreateLabel} 0 51u 100% 52u "$1$\r$\n× でトレイに格納しても送信は続きます。終了するにはトレイのアイコンを右クリックし「終了」を選びます。"
  Pop $0
  ${If} $StatusCode == 0
    ${NSD_CreateCheckBox} 0 111u 100% 15u "SumiMic を開く"
    Pop $Launch
    ${NSD_Check} $Launch
  ${EndIf}
  GetDlgItem $0 $HWNDPARENT 1
  ${NSD_SetText} $0 "完了"
  nsDialogs::Show
FunctionEnd

Function FinishLeave
  ${If} $StatusCode == 0
    ${NSD_GetState} $Launch $0
    ${If} $0 == ${BST_CHECKED}
      Exec '"$INSTDIR\SumiMic.exe"'
    ${EndIf}
  ${EndIf}
FunctionEnd

Function un.onInit
  SetShellVarContext current
  SetRegView 64
  ReadRegStr $0 HKCU "${ARP}" "InstallLocation"
  ${If} $0 != $INSTDIR
    SetErrorLevel 1605
    Abort
  ${EndIf}
  !insertmacro CheckClosed
FunctionEnd

Section "Uninstall"
  ; Never remove a shared USB driver or recurse through user-added files.
  !insertmacro UninstallPayload
  DeleteRegValue HKCU "${SETTINGS}" "UsbId"
  DeleteRegValue HKCU "${SETTINGS}" "Light"
  DeleteRegValue HKCU "${SETTINGS}" "CheckUpdates"
  DeleteRegValue HKCU "${SETTINGS}" "AutoInstall"
  DeleteRegValue HKCU "${SETTINGS}" "ResumeSending"
  DeleteRegValue HKCU "${SETTINGS}" "OverlapFocus"
  DeleteRegValue HKCU "${SETTINGS}" "VoiceSeparation"
  DeleteRegValue HKCU "${SETTINGS}" "UseGpu"
  DeleteRegValue HKCU "${SETTINGS}" "ActiveStreamV1"
  DeleteRegKey /ifempty HKCU "${SETTINGS}"
  ReadRegStr $0 HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "SumiMic"
  ${If} $0 == '"$INSTDIR\SumiMic.exe" --tray'
    DeleteRegValue HKCU "Software\Microsoft\Windows\CurrentVersion\Run" "SumiMic"
  ${EndIf}
  Delete "$LOCALAPPDATA\SumiMic\voice-v1.dat"
  RMDir "$LOCALAPPDATA\SumiMic\Updates"
  RMDir "$LOCALAPPDATA\SumiMic"
  Delete "$DESKTOP\SumiMic.lnk"
  Delete "$SMPROGRAMS\SumiMic.lnk"
  DeleteRegKey HKCU "${ARP}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
