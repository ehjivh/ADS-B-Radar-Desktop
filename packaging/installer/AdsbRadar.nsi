; ADS-B Radar for Windows NSIS インストーラースクリプト（ユーザー単位・管理者権限不要・日本語 UI）
; build-installer.ps1 から /INPUTCHARSET UTF8 /D... オプション付きで呼び出される。

Unicode True
RequestExecutionLevel user
SetCompressor /SOLID lzma

!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "FileFunc.nsh"

!insertmacro GetSize

; --- 既定値（makensis /D で上書き可能） ---
!ifndef APP_NAME
  !define APP_NAME "ADS-B Radar"
!endif
!ifndef APP_SHORT_NAME
  !define APP_SHORT_NAME "AdsbRadar"
!endif
!ifndef APP_PUBLISHER
  !define APP_PUBLISHER "Tatsuki Yonezawa"
!endif
!ifndef APP_EXE
  !define APP_EXE "AdsbRadar.Windows.exe"
!endif
!ifndef APP_URL
  !define APP_URL "https://github.com/ehjivh/ADS-B-Radar-Desktop"
!endif
!ifndef APP_VERSION
  !define APP_VERSION "0.1.0"
!endif
!ifndef APP_VERSION_NUMERIC
  !define APP_VERSION_NUMERIC "0.1.0.0"
!endif
!ifndef PUBLISH_DIR
  !define PUBLISH_DIR "..\..\dist\windows-unpackaged"
!endif
!ifndef OUTPUT_FILE
  !define OUTPUT_FILE "..\..\dist\windows\AdsbRadar-${APP_VERSION}-windows-x64-setup.exe"
!endif
!ifndef UNINSTALL_REG_KEY
  !define UNINSTALL_REG_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\AdsbRadarDesktop"
!endif

; --- 基本設定 ---
Name "${APP_NAME} ${APP_VERSION}"
OutFile "${OUTPUT_FILE}"
InstallDir "$LOCALAPPDATA\Programs\${APP_SHORT_NAME}"
InstallDirRegKey HKCU "${UNINSTALL_REG_KEY}" "InstallLocation"
BrandingText "${APP_NAME}"

; --- バージョン情報 ---
VIProductVersion "${APP_VERSION_NUMERIC}"
VIAddVersionKey /LANG=1041 "ProductName" "${APP_NAME}"
VIAddVersionKey /LANG=1041 "FileDescription" "${APP_NAME} セットアップ"
VIAddVersionKey /LANG=1041 "FileVersion" "${APP_VERSION}"
VIAddVersionKey /LANG=1041 "ProductVersion" "${APP_VERSION}"
VIAddVersionKey /LANG=1041 "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey /LANG=1041 "LegalCopyright" "Copyright (c) 2026 ${APP_PUBLISHER}"

; --- Modern UI 2 設定 ---
!define MUI_ABORTWARNING
!ifdef APP_ICON
  ; インストーラーとアンインストーラーは同一の .ico を指定してサイズ不一致を防ぐ
  !define MUI_ICON "${APP_ICON}"
  !define MUI_UNICON "${APP_ICON}"
  !define SHORTCUT_ICON "$INSTDIR\AdsbRadar.ico"
!else
  !define SHORTCUT_ICON "$INSTDIR\${APP_EXE}"
!endif

!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "${APP_NAME} を起動する"

; --- ウィザードページ ---
!insertmacro MUI_PAGE_WELCOME
!ifdef LICENSE_FILE
  !insertmacro MUI_PAGE_LICENSE "${LICENSE_FILE}"
!endif
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH

; --- 言語（日本語 UI） ---
!insertmacro MUI_LANGUAGE "Japanese"

Function .onInit
  SetShellVarContext current
FunctionEnd

Function un.onInit
  SetShellVarContext current
FunctionEnd

; --- インストールセクション ---
Section "ADS-B Radar 本体（必須）" SecMain
  SectionIn RO

  ; 実行中チェック（既存 EXE がロックされていれば中止）
  ${If} ${FileExists} "$INSTDIR\${APP_EXE}"
    ClearErrors
    FileOpen $R9 "$INSTDIR\${APP_EXE}" a
    ${If} ${Errors}
      MessageBox MB_ICONEXCLAMATION|MB_OK "${APP_NAME} が起動中です。アプリを終了してから再実行してください。"
      Abort
    ${EndIf}
    FileClose $R9
  ${EndIf}

  ; 上書きインストール時: 旧アンインストーラーを実行して旧配布ファイルを整理する
  ; %LocalAppData%\AdsbRadarDesktop の設定・キャッシュ・認証情報は保持される
  ${If} ${FileExists} "$INSTDIR\Uninstall.exe"
    DetailPrint "以前のバージョンのファイルを整理しています..."
    ExecWait '"$INSTDIR\Uninstall.exe" /S _?=$INSTDIR' $R0
    Delete "$INSTDIR\Uninstall.exe"
  ${EndIf}

  ; 配布ファイルの配置
  !ifdef INSTALL_FILES_NSH
    !include "${INSTALL_FILES_NSH}"
  !else
    SetOutPath "$INSTDIR"
    File /r "${PUBLISH_DIR}\*.*"
  !endif

  !ifdef APP_ICON
    SetOutPath "$INSTDIR"
    File "/oname=AdsbRadar.ico" "${APP_ICON}"
  !endif

  ; アンインストーラー生成
  WriteUninstaller "$INSTDIR\Uninstall.exe"

  ; スタートメニューショートカット（ユーザー単位）
  CreateDirectory "$SMPROGRAMS\${APP_SHORT_NAME}"
  SetOutPath "$INSTDIR"
  CreateShortCut "$SMPROGRAMS\${APP_SHORT_NAME}\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "${SHORTCUT_ICON}" 0

  ; 「インストールされているアプリ」登録（HKCU）
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "DisplayName" "${APP_NAME}"
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "DisplayVersion" "${APP_VERSION}"
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "DisplayIcon" "${SHORTCUT_ICON}"
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegStr HKCU "${UNINSTALL_REG_KEY}" "URLInfoAbout" "${APP_URL}"
  WriteRegDWORD HKCU "${UNINSTALL_REG_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL_REG_KEY}" "NoRepair" 1

  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNINSTALL_REG_KEY}" "EstimatedSize" "$0"
SectionEnd

Section "デスクトップにショートカットを作成" SecDesktop
  SetOutPath "$INSTDIR"
  CreateShortCut "$DESKTOP\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "${SHORTCUT_ICON}" 0
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecMain} "${APP_NAME} 本体とスタートメニューのショートカットをインストールします。"
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "デスクトップに ${APP_NAME} を起動するショートカットを作成します。"
!insertmacro MUI_FUNCTION_DESCRIPTION_END

; --- アンインストールセクション ---
Section "Uninstall"
  ${If} ${FileExists} "$INSTDIR\${APP_EXE}"
    ClearErrors
    FileOpen $R9 "$INSTDIR\${APP_EXE}" a
    ${If} ${Errors}
      MessageBox MB_ICONEXCLAMATION|MB_OK "${APP_NAME} が起動中です。アプリを終了してからアンインストールしてください。"
      Abort
    ${EndIf}
    FileClose $R9
  ${EndIf}

  Delete "$SMPROGRAMS\${APP_SHORT_NAME}\${APP_NAME}.lnk"
  RMDir "$SMPROGRAMS\${APP_SHORT_NAME}"
  Delete "$DESKTOP\${APP_NAME}.lnk"

  !ifdef UNINSTALL_FILES_NSH
    !include "${UNINSTALL_FILES_NSH}"
  !else
    Delete "$INSTDIR\${APP_EXE}"
    Delete "$INSTDIR\AdsbRadar.Windows.dll"
    Delete "$INSTDIR\AdsbRadar.Core.dll"
    Delete "$INSTDIR\resources.pri"
    RMDir /r "$INSTDIR\Assets"
  !endif

  Delete "$INSTDIR\AdsbRadar.ico"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  DeleteRegKey HKCU "${UNINSTALL_REG_KEY}"

  ; 注: ユーザーデータ（%LocalAppData%\AdsbRadarDesktop）は保持し、ここでは削除しない。
SectionEnd
