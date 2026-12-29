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
!include "payload.nsh"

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
Page custom SelectMode ModeSelected
!insertmacro MUI_PAGE_INSTFILES
Page custom FinishDisplay FinishLeave
!define MUI_UNCONFIRMPAGE_TEXT_TOP "SumiMic 本体と付属ファイルをこのユーザーから削除します。USBip は他のアプリでも使えるため残ります。不要な場合は Windows の「インストールされているアプリ」から別途削除できます。"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "Japanese"

!macro CheckClosed
  IfFileExists "$INSTDIR\SumiMic.exe" 0 closed
  ClearErrors
  FileOpen $0 "$INSTDIR\SumiMic.exe" a
  IfErrors 0 canWrite
  MessageBox MB_ICONEXCLAMATION|MB_OK "SumiMic を終了してからもう一度お試しください。" /SD IDOK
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
  ; A silent /S installation has no choice page, so it is always app-only.
  StrCpy $Mode "app"
  ${IfNot} ${AtLeastBuild} 18362
    MessageBox MB_ICONEXCLAMATION|MB_OK "Windows 10 バージョン 1903 以降の x64 環境が必要です。" /SD IDOK
    SetErrorLevel 1150
    Abort
  ${EndIf}
  !insertmacro CheckClosed
  CreateFont $Bold "$(^Font)" "$(^FontSize)" 700
FunctionEnd

Function SelectMode
  !insertmacro MUI_HEADER_TEXT "インストールする機能を選択" "マイクのノイズ除去と自動音量調整   /   Windows x64 個人テスト用"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${If} ${FileExists} "$PROGRAMFILES64\USBip\usbip.exe"
    StrCpy $Mode "existing"
    ${NSD_CreateLabel} 0 4u 100% 32u "USBip が見つかりました。既存のドライバーは変更せず、SumiMic 本体をこのユーザー用にインストールします。"
    Pop $0
    ${NSD_CreateLabel} 0 44u 100% 32u "送信を開始してから Teams / Discord のマイクに SumiMic を選びます。"
    Pop $0
  ${Else}
    ${NSD_CreateRadioButton} 0 0 100% 14u "SumiMic と仮想マイクを追加する（USBip・Teams / Discord 用）"
    Pop $Radio
    SendMessage $Radio ${WM_SETFONT} $Bold 1
    ${NSD_CreateLabel} 11u 16u 96% 34u "USBip 0.9.8.1 と Visual C++ ランタイムを追加します。管理者の承認時に発行元 Cloudyne Systems (Scheibling Consulting AB) を確認してください。"
    Pop $0
    ${NSD_CreateRadioButton} 0 53u 100% 14u "SumiMic 本体のみ（試聴・導入済みの VB-CABLE 用）"
    Pop $0
    SendMessage $0 ${WM_SETFONT} $Bold 1
    ${NSD_Check} $0
    ${NSD_CreateLabel} 11u 69u 96% 18u "管理者権限は不要です。後から仮想マイクを追加できます。"
    Pop $0
    ${NSD_CreateLabel} 0 90u 100% 38u "USBip の導入中は USB 3.0 ハブが再起動し、機器が一時的に切れます。先に転送・通話・録音を終え、復元ポイントを作成してください。Windows の自動再起動は行いません。"
    Pop $0
    SetCtlColors $0 884700 transparent
  ${EndIf}
  ${NSD_CreateLabel} 0 130u 100% 11u "インストール先　$INSTDIR"
  Pop $0
  nsDialogs::Show
FunctionEnd

Function ModeSelected
  ${If} $Mode != "existing"
    ${NSD_GetState} $Radio $0
    ${If} $0 == ${BST_CHECKED}
      StrCpy $Mode "mic"
    ${Else}
      StrCpy $Mode "app"
    ${EndIf}
  ${EndIf}
FunctionEnd

Section "SumiMic"
  SetOverwrite on
  !insertmacro InstallPayload
  SetOutPath "$INSTDIR"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  CreateShortcut "$SMPROGRAMS\SumiMic.lnk" "$INSTDIR\SumiMic.exe"
  WriteRegStr HKCU "${ARP}" "DisplayName" "SumiMic"
  WriteRegStr HKCU "${ARP}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${ARP}" "DisplayIcon" "$INSTDIR\SumiMic.exe"
  WriteRegStr HKCU "${ARP}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${ARP}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKCU "${ARP}" "EstimatedSize" ${SIZE_KIB}
  WriteRegDWORD HKCU "${ARP}" "NoModify" 1
  WriteRegDWORD HKCU "${ARP}" "NoRepair" 1

  StrCpy $StatusCode 0
  ${If} $Mode == "app"
    StrCpy $Summary "本体のみを導入しました。スタートメニューから SumiMic を開き、「4秒録音して試聴」で音声を確認できます。仮想マイクは後から追加できます。"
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
      StrCpy $Summary "USBip クライアントを確認しました。SumiMic で「送信を開始」を押した後、Teams / Discord のマイクに SumiMic を選んでください。"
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
SectionEnd

Function FinishDisplay
  !insertmacro MUI_HEADER_TEXT "SumiMic 本体のインストールが完了しました" "スタートメニューから SumiMic を開けます。"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateLabel} 0 3u 100% 43u "$Summary"
  Pop $0
  SendMessage $0 ${WM_SETFONT} $Bold 1
  ${NSD_CreateLabel} 0 54u 100% 42u "初めて使うときは、ヘッドホンで「4秒録音して試聴」をお試しください。通話中は SumiMic を開いたままにします。終了前に通話をミュートしてください。"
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
  Delete "$SMPROGRAMS\SumiMic.lnk"
  DeleteRegKey HKCU "${ARP}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
