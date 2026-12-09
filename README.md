# MySword Viewer

Windows용 MySword 모듈(`.mybible`) 뷰어입니다. WebView2로 모듈 내용을 렌더링합니다.

## 다운로드 / 설치

최신 설치 파일은 **[Releases](https://github.com/guiewoolee-star/MySwordViewer/releases)** 페이지에서 받을 수 있습니다.

- **Windows 설치 프로그램**: [MySwordViewer-Setup-3.0.exe](https://github.com/guiewoolee-star/MySwordViewer/releases/download/v3.0.0/MySwordViewer-Setup-3.0.exe) (v3.0.0, 약 56MB)
- 실행 후 안내에 따라 설치하면 시작 메뉴/바탕 화면 바로가기가 생성됩니다.
- 설치 프로그램은 자체 포함(self-contained) 빌드이므로 **.NET 런타임 설치가 필요 없습니다**.
- 요구 사항: Windows 10/11 + WebView2 Runtime (Windows 11 및 최신 Windows 10에는 기본 탑재)

사용 설명서는 저장소의 `manual-*.html` 및 각 언어별 PDF(`MySwordViewer-Manual-*.pdf`, `MySwordViewer-사용설명서.pdf`)를 참조하세요.

## 지원 형식

`.mybible` 파일은 SQLite 데이터베이스이며, 접두어로 모듈 유형을 구분합니다.

| 확장자 | 유형 |
|---|---|
| `.bbl.mybible` | 성경 — 책/장 선택, 이전/다음 장, 절 번호, 강한번호·매핑·주석 링크 표시 |
| `.cmt.mybible` | 주석 — 테이블 브라우저 |
| `.dct.mybible` | 사전 — 테이블 브라우저 (본문 HTML 렌더링) |
| `.bok.mybible` | 도서 — 테이블 브라우저 |
| `.jor.mybible` | 저널 — 테이블 브라우저 |
| 기타 `.mybible` | SQLite 테이블 브라우저 (Details 등 모든 테이블 열람 가능) |

SQLite가 아닌 파일을 열면 텍스트로 표시합니다.

## 실행

빌드 없이 바로 실행:

```
publish\MySwordViewer.exe "경로\모듈.bbl.mybible"
```

또는 소스에서:

```
dotnet build -c Release
dotnet run --project MySwordViewer.csproj -- "경로\모듈.mybible"
```

요구 사항: .NET 8 SDK(빌드 시), WebView2 Runtime(Windows 10/11 기본 탑재)

## 파일 연결 등록 (탐색기 더블클릭 / Enter로 열기)

두 가지 방법 중 하나:

1. **앱에서**: 실행 후 도구 모음의 **"파일 연결 등록"** 버튼 클릭 (HKCU 등록, 관리자 권한 불필요)
2. **수동**: `install_file_association.reg`를 메모장으로 열어 exe 경로를 실제 위치로 수정한 뒤 더블클릭

등록 후에는 탐색기에서 `.mybible` 파일을 더블클릭하거나 Enter를 누르면 MySword Viewer가 파일 경로를 인자로 받아 열립니다.

## 기능

- 파일 열기 대화상자 / 드래그 앤 드롭 / 명령줄 인자
- 성경 모듈: 책·장 드롭다운, 이전/다음 장 이동(책 경계 포함), 절별 표시
- theWord 스타일 GBF 태그 변환: `<FI>`(이탤릭), `<FR>`(빨간 글씨), `<RF>`(역자 주),
  `<RX>`(성경 참조 링크 — 클릭 시 해당 장으로 이동), `<TS>`(제목), `<WG>/<WH>`(Strong 번호),
  `<WT>`(형태소), `<PI>/<PF>`(들여쓰기), `<CM>`(문단 끝), 인터리니어 `<Q>` 블록(원어/음역/번역)
- `Details.VerseRules` 정규식 규칙 적용, `Details.CustomCSS` 스타일 적용
- RTL(오른쪽→왼쪽) 언어 모듈 지원
- 기타 모듈: 테이블 목록 + 페이지네이션 테이블 뷰어 (HTML 내용은 렌더링)

## 프로젝트 구조

```
Program.cs          진입점 (명령줄 인자 전달)
MainForm.cs         WinForms UI + WebView2 + 파일 연결 등록
SqliteModule.cs     .mybible(SQLite) 열기/쿼리
GbfConverter.cs     GBF 태그 → HTML 변환, VerseRules 적용
Html.cs             WebView2용 HTML 페이지 생성
BookNames.cs        66권 성경 책 이름 매핑
```
