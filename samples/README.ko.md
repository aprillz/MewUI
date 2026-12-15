# MewUI 샘플

이 폴더에는 MewUI의 컨트롤, 확장 패키지, 플랫폼 기능을 보여주는 예제 앱이 들어 있습니다. FBASample을 뺀 모든 샘플은 저장소의 소스를 프로젝트로 참조하므로, 저장소를 받은 그대로 빌드하고 실행할 수 있습니다.

## 실행 방법

저장소 루트에서 `dotnet run`으로 실행합니다. 모든 샘플은 .NET 10 SDK가 필요합니다.

```powershell
dotnet run --project samples/MewUI.Gallery
```

샘플에 옵션을 넘길 때는 `--` 뒤에 적습니다.

```powershell
dotnet run --project samples/MewUI.Gallery -- --vg
```

### 그리기 백엔드 고르기

Windows에서는 대부분의 샘플이 Direct2D로 그리고, 아래 옵션으로 백엔드를 바꿀 수 있습니다. **macOS와 Linux에서는 MewVG(macOS는 Metal, Linux는 OpenGL)로 그리며 옵션이 없습니다.**

| 옵션 | Windows 백엔드 |
|---|---|
| (없음) | Direct2D |
| `--gdi` | GDI |
| `--vg` | MewVG (OpenGL) |

샘플마다 참조하는 백엔드가 달라 일부 옵션이 없을 수 있습니다. 샘플별 옵션은 아래 설명에 적었습니다.

## 샘플 목록

| 분류 | 샘플 | 패키지·플랫폼 | 내용 |
|---|---|---|---|
| 처음 볼 샘플 | [MewUI.Gallery](MewUI.Gallery) |  | 내장 컨트롤과 기능을 페이지별로 모두 보여주는 갤러리입니다. 처음 보신다면 이 샘플부터 실행하세요. |
| 처음 볼 샘플 | [MewUI.Sample](MewUI.Sample) |  | 바인딩, 명령, 입력 검증, 툴팁과 컨텍스트 메뉴를 한 창에서 보여주는 작은 데모입니다. |
| 처음 볼 샘플 | [FBASample](FBASample) |  | 프로젝트 파일 없이 `.cs` 파일 하나로 실행하는 파일 기반 앱 예제입니다. NuGet 패키지를 참조합니다. |
| 확장 패키지 | [MewUI.Markdown.Sample](MewUI.Markdown.Sample) | `MewUI.Markdown`, `MewUI.Markdown.Math` | Markdown 원문과 렌더링 결과를 나란히 놓고 비교합니다. GFM, HTML, 수식 표시를 켜고 끌 수 있습니다. |
| 확장 패키지 | [MewUI.Svg.Sample](MewUI.Svg.Sample) | `MewUI.Svg` | SVG 파일과 아이콘 모음(Fluent Icons, Simple Icons)을 벡터로 그리고, PNG 기준 이미지와 비교합니다. 확대와 이동을 지원합니다. |
| 확장 패키지 | [MewUI.Skia.Sample](MewUI.Skia.Sample) | `MewUI.Skia` | MewUI 화면 안에 SkiaSharp로 그린 영역을 넣습니다. Windows에서는 `--gdigl`로 GDI와 OpenGL Skia 조합도 쓸 수 있습니다. |
| 확장 패키지 | [MewUI.MewCharts.Sample](MewUI.MewCharts.Sample) | `MewUI.MewCharts` | 선, 막대, 원, 산점도, 극좌표, 누적 차트 같은 차트 종류와 축, 이벤트, 디자인 옵션을 보여줍니다. |
| 확장 패키지 | [MewUI.MewDock.Sample](MewUI.MewDock.Sample) | `MewUI.MewDock` | 문서 탭과 도구 pane을 끌어서 배치하는 도킹 레이아웃입니다. JSON으로 초기 배치를 정의합니다. |
| 확장 패키지 | [MewUI.MewvalonEdit.Sample](MewUI.MewvalonEdit.Sample) | `MewUI.MewvalonEdit` | 구문 강조, 자동 완성, 제어 문자 표시를 갖춘 코드 편집기입니다. 여러 언어의 예제 파일을 열어 볼 수 있습니다. |
| 확장 패키지 | [MewUI.Terminal.Sample](MewUI.Terminal.Sample) | `MewUI.Terminal` | 탭마다 셸을 띄우는 터미널 앱입니다. `--shell`로 실행할 셸을, `--font-size`로 글자 크기를 정합니다. |
| 확장 패키지 | [MewUI.Geometry.Sample](MewUI.Geometry.Sample) | `MewUI.Geometry` | 도형의 합치기, 포함·교차 판정, 면적, 평탄화, 윤곽 같은 기하 연산의 입력과 결과를 보여줍니다. |
| 확장 패키지 | [MewUI.WebView2.Win32.Sample](MewUI.WebView2.Win32.Sample) | `MewUI.WebView2.Win32` | MewUI 창 안에 웹 페이지를 띄우는 탭 브라우저입니다. Windows 전용입니다. |
| 그래픽과 렌더링 | [MewUI.LiquidGlass.Sample](MewUI.LiquidGlass.Sample) |  | 직접 작성한 픽셀 셰이더(`ShaderFilter`)를 요소 백드롭으로 써서 뒤의 배경을 굴절시키는 유리 효과입니다. 셰이더는 HLSL, GLSL, Metal 세 가지로 들어 있고, 굴절·블러·광택 값을 화면에서 조절할 수 있습니다. |
| 그래픽과 렌더링 | [MewUI.Weather.Sample](MewUI.Weather.Sample) |  | 움직이는 하늘을 `BackdropFilter`로 흐리게 비추는 날씨 카드 앱입니다. 날씨 데이터는 샘플 안에 고정되어 있습니다. Windows에서는 MewVG가 기본이고 `--d2d`로 Direct2D를 고릅니다. `--city`로 처음 보일 도시를, `--fullscreen`으로 전체 화면을 정합니다. |
| 그래픽과 렌더링 | [MewUI.WriteableBitmapSample](MewUI.WriteableBitmapSample) |  | `WriteableBitmap`에 픽셀을 직접 써서 만드는 사용자 정의 컨트롤 예제입니다. 마우스로 그리는 캔버스, 그라디언트, 실시간 플라스마 효과, 차트가 들어 있습니다. |
| 그래픽과 렌더링 | [MewUI.Video.Sample](MewUI.Video.Sample) |  | FFmpeg로 영상을 디코딩해 재생합니다. 플랫폼별 하드웨어 디코딩과 GPU 직접 표시 경로를 씁니다. FFmpeg 라이브러리가 필요하며, 준비 방법은 샘플의 README에 있습니다. |
| 플랫폼 통합 | [MewUI.Gallery.Browser](MewUI.Gallery.Browser) | 브라우저 | Gallery를 WebAssembly와 WebGL로 브라우저에서 실행합니다. Gallery 소스 파일을 그대로 공유합니다. |
| 플랫폼 통합 | [MewUI.Windowless.Sample](MewUI.Windowless.Sample) | Windows, macOS, Linux | 창 없이 시작해 전역 단축키(`Ctrl+Alt+Space`)를 누를 때만 창을 띄웁니다. Windows와 macOS에서는 시스템 트레이 아이콘(`TrayIcon`)도 보여줍니다. |
| 플랫폼 통합 | [MewUI.WinFormsHost.Win32.Sample](MewUI.WinFormsHost.Win32.Sample) | Windows | Windows Forms 컨트롤을 MewUI 레이아웃 안에 넣는 방법입니다. 호스트 코드는 패키지가 아니라 샘플에 들어 있어 복사해 쓰도록 되어 있습니다. |
| 앱 예제 | [MewUI.TaskManager.Sample](MewUI.TaskManager.Sample) |  | 프로세스 목록과 CPU, 메모리, 디스크, 네트워크, GPU 사용량 그래프를 보여주는 작업 관리자입니다. Windows, macOS, Linux에서 각 운영체제의 정보를 읽습니다. |

## Gallery 실행 옵션

Gallery는 Windows, macOS, Linux(X11)에서 실행되고, Linux에서는 X11 없이 화면에 직접 그리는 프레임버퍼 플랫폼으로도 실행할 수 있습니다.

| 옵션 | 내용 |
|---|---|
| `--gdi`, `--vg` | Windows 백엔드 선택 |
| `--framebuffer` | Linux에서 프레임버퍼 플랫폼으로 실행 (개발 빌드에서만) |
| `--fbdev` | 프레임버퍼 플랫폼에서 GPU(DRM/KMS) 대신 CPU(fbdev) 경로 사용 |
| `--no-cursor` | 프레임버퍼 플랫폼에서 마우스 커서를 그리지 않음 |

Native AOT로 배포할 때 Linux 실행 파일은 플랫폼 하나만 담습니다. 기본은 X11이고, 프레임버퍼용은 `-p:MewUIPlatform=Framebuffer`를 붙여 따로 만듭니다.

```powershell
dotnet publish samples/MewUI.Gallery -c Release -r linux-arm64 -p:PublishAot=true -p:MewUIPlatform=Framebuffer
```

Linux 실행 파일은 해당 Linux 장비에서 publish합니다.
