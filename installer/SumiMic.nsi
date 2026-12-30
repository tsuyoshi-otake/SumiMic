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
Caption "$(UiSetupCaption)"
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
!define MUI_UNCONFIRMPAGE_TEXT_TOP "$(UiRemoveInfo)"
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!include "languages.nsh"

!macro CheckClosed
  IfFileExists "$INSTDIR\SumiMic.exe" 0 closed
  ClearErrors
  FileOpen $0 "$INSTDIR\SumiMic.exe" a
  IfErrors 0 canWrite
  MessageBox MB_ICONEXCLAMATION|MB_OK "$(UiCloseFirst)" /SD IDOK
  SetErrorLevel 32
  Abort
  canWrite:
  FileClose $0
  closed:
!macroend

Function .onInit
  !insertmacro UsePreferredLanguage
  SetShellVarContext current
  SetRegView 64
  StrCpy $INSTDIR "$LOCALAPPDATA\Programs\SumiMic"
  SetAutoClose true
  ; Only ModeSelected can enable USBip. Silent /S skips the choice page.
  StrCpy $Mode "app"
  ${IfNot} ${AtLeastBuild} 18362
    MessageBox MB_ICONEXCLAMATION|MB_OK "$(UiRequireWindows)" /SD IDOK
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
  !insertmacro MUI_HEADER_TEXT "$(UiSelectFeatures)" "$(UiSetupPrivacy)"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateRadioButton} 0 0 100% 14u "$(UiFullInstall)"
  Pop $Radio
  SendMessage $Radio ${WM_SETFONT} $Bold 1
  ${NSD_Check} $Radio
  ${If} ${FileExists} "$PROGRAMFILES64\USBip\usbip.exe"
    ${NSD_CreateLabel} 11u 16u 96% 34u "$(UiReuseUsb)"
    Pop $0
  ${Else}
    ${NSD_CreateLabel} 11u 16u 96% 34u "$(UiPublisherWarning)"
    Pop $0
    ${NSD_CreateLabel} 0 90u 100% 38u "$(UiHubWarning)"
    Pop $0
    SetCtlColors $0 884700 transparent
  ${EndIf}
  ${NSD_CreateRadioButton} 0 53u 100% 14u "$(UiAppOnly)"
  Pop $0
  SendMessage $0 ${WM_SETFONT} $Bold 1
  ${NSD_CreateLabel} 11u 69u 96% 18u "$(UiNoAdmin)"
  Pop $0
  ${NSD_CreateLabel} 0 130u 100% 11u "$(UiDestinationPath)"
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
  !insertmacro MUI_HEADER_TEXT "$(UiUsbIdTitle)" "$(UiUserId)"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    SetErrorLevel 1603
    Quit
  ${EndIf}
  ${NSD_CreateLabel} 0 0 100% 17u "$(UiHexDigits)"
  Pop $0
  ${NSD_CreateLabel} 0 22u 42% 13u "$(UiVid)"
  Pop $0
  ${NSD_CreateText} 0 37u 43% 15u "$UsbVid"
  Pop $VidEdit
  ${NSD_CreateLabel} 50% 22u 46% 13u "$(UiPid)"
  Pop $0
  ${NSD_CreateText} 50% 37u 43% 15u "$UsbPid"
  Pop $PidEdit
  ${NSD_CreateLabel} 0 62u 100% 38u "$(UiTestIdWarning)"
  Pop $0
  SetCtlColors $0 884700 transparent
  ${NSD_CreateCheckbox} 0 107u 100% 15u "$(UiTestConsent)"
  Pop $TestConsent
  ${NSD_CreateLabel} 0 128u 100% 13u "$(UiIdRights)"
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
    MessageBox MB_ICONEXCLAMATION|MB_OK "$(UiSetupIdError)"
    Abort
  ${EndIf}
  ${If} $UsbVid == "${TEST_VID}"
  ${AndIf} $UsbPid == "${TEST_PID}"
    ${NSD_GetState} $TestConsent $0
    ${If} $0 != ${BST_CHECKED}
      MessageBox MB_ICONEXCLAMATION|MB_OK "$(UiConsentRequired)"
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
      MessageBox MB_ICONEXCLAMATION|MB_OK "$(UiIdWriteError)"
      SetErrorLevel 1603
      Abort
    ${EndIf}
    ${If} ${FileExists} "$PROGRAMFILES64\USBip\usbip.exe"
      StrCpy $Mode "existing"
    ${EndIf}
  ${EndIf}
  StrCpy $StatusCode 0
  ${If} $Mode == "app"
    StrCpy $Summary "$(UiAppInstalled)"
  ${Else}
    ${If} $Mode == "mic"
      DetailPrint "$(UiUsbPublisher)"
      DetailPrint "$(UiApproveDriver)"
      ClearErrors
      ExecWait '"$INSTDIR\SumiMic.exe" --install-microphone' $StatusCode
      ${If} ${Errors}
        StrCpy $StatusCode 1603
      ${EndIf}
    ${EndIf}
    ${If} $StatusCode == 0
      StrCpy $Summary "$(UiClientReady)"
    ${ElseIf} $StatusCode == 3010
      StrCpy $Summary "$(UiRestartWindows)"
    ${ElseIf} $StatusCode == 1223
      StrCpy $Summary "$(UiAddCanceled)"
    ${ElseIf} $StatusCode == 1638
      StrCpy $Summary "$(UiExistingClient)"
    ${ElseIf} $StatusCode == 13
      StrCpy $Summary "$(UiDriverHash)"
    ${Else}
      StrCpy $Summary "$(UiDriverError)"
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
    DetailPrint "$(UiOpeningWizard)"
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
  !insertmacro MUI_HEADER_TEXT "$(UiSetupComplete)" "$(UiShortcuts)"
  nsDialogs::Create 1018
  Pop $0
  ${If} $0 == error
    Abort
  ${EndIf}
  ${NSD_CreateLabel} 0 3u 100% 43u "$Summary"
  Pop $0
  SendMessage $0 ${WM_SETFONT} $Bold 1
  ${If} $VoiceResult == 0
    StrCpy $1 "$(UiVoiceSaved)"
  ${ElseIf} $VoiceResult == 2
    StrCpy $1 "$(UiVoiceUnchanged)"
  ${Else}
    StrCpy $1 "$(UiVoiceCheck)"
  ${EndIf}
  ${NSD_CreateLabel} 0 51u 100% 52u "$(UiTrayInfo)"
  Pop $0
  ${If} $StatusCode == 0
    ${NSD_CreateCheckBox} 0 111u 100% 15u "$(UiOpen)"
    Pop $Launch
    ${NSD_Check} $Launch
  ${EndIf}
  GetDlgItem $0 $HWNDPARENT 1
  ${NSD_SetText} $0 "$(UiFinish)"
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
  !insertmacro UsePreferredLanguage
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
  DeleteRegValue HKCU "${SETTINGS}" "Language"
  DeleteRegValue HKCU "${SETTINGS}" "Light"
  DeleteRegValue HKCU "${SETTINGS}" "CheckUpdates"
  DeleteRegValue HKCU "${SETTINGS}" "AutoInstall"
  DeleteRegValue HKCU "${SETTINGS}" "ResumeSending"
  DeleteRegValue HKCU "${SETTINGS}" "OverlapFocus"
  DeleteRegValue HKCU "${SETTINGS}" "VoiceSeparation"
  DeleteRegValue HKCU "${SETTINGS}" "UseGpu"
  DeleteRegValue HKCU "${SETTINGS}" "GpuAdapter"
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
