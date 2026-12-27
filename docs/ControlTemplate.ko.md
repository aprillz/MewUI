# 컨트롤 템플릿 (ControlTemplate)

## 개요

- `ControlTemplate`은 **컨트롤의 시각 트리를 교체 가능한 정의(definition)로 분리**하는 장치입니다.
- 컨트롤은 public 속성(logical 상태: `Content`, `Header` 등)을 유지한 채, 실제로 그려지고
  배치되는 트리(visual)를 템플릿이 소유합니다.
- **템플릿은 opt-in입니다.** `Template`이 null이면(기본값) 컨트롤은 기존의 자체 렌더링
  경로를 그대로 사용하며, 성능 특성도 변하지 않습니다. 템플릿을 설정한 컨트롤만
  템플릿 경로로 동작합니다.
- 단, 일부 조합 컨트롤(`NumericUpDown`, `DropDownButton`, `SplitButton`, `ComboBox`, `DatePicker`,
  `ColorPicker`, `Expander`)은 테마 기본
  스타일이 템플릿을 공급하는
  **기본 템플릿** 컨트롤입니다. 이 경우 로컬 `Template` 없이도 항상 템플릿 경로로
  동작합니다(아래 "기본 템플릿" 절).

```csharp
// 정의: 시각 트리의 청사진. 여러 컨트롤 인스턴스에 재사용 가능.
var template = new DelegateControlTemplate<ContentControl>((owner, ctx) =>
{
    var presenter = new ContentPresenter();
    var chrome = new Border { Child = presenter };
    ctx.Bind(chrome, Control.BackgroundProperty);
    return chrome;                       // 반환값이 visual root
});

host.Template = template;                // 적용. 빌드는 다음 measure에서 lazy로 일어남
```

---

## 상세 설명

### <a id="model"></a>정의와 인스턴스

- `ControlTemplate`(정의)은 상태를 갖지 않는 청사진입니다. 하나의 정의를 컨트롤 100개에
  적용하면 `Build`가 100번 호출되어 **서로 독립된 트리 100벌**이 만들어집니다.
- 빌드 산출물(visual root, 파트 명부)은 컨트롤 인스턴스가 소유합니다. 정의 객체에
  요소를 저장하면 여러 컨트롤이 한 요소를 공유하는 사고가 나므로 금지합니다.
- 예외적으로, 창 하나에만 쓰는 템플릿이라면 필드 요소를 델리게이트로 캡처하는
  **인스턴스 전용 템플릿** 패턴을 쓸 수 있습니다(아래 커스텀 chrome 예 참고).
  이 경우 그 정의는 다른 컨트롤에 재사용할 수 없습니다.

### <a id="lifecycle"></a>적용 수명주기

1. **파트는 `OnApplyTemplate`부터 존재합니다.** `Template` 대입은 빌드를 예약할 뿐이고
   (다음 measure에서 lazy 빌드), 생성자나 대입 직후의 `GetTemplateChild`는 null입니다.
2. **`Build`는 컨트롤이 트리에 붙고 스타일이 해석된 뒤에 불립니다.** `Build` 안에서 테마/DPI
   값을 읽을 수는 있지만, 테마나 DPI가 바뀌어도 트리는 **유지**되므로 거기서 읽은 값은 빌드
   당시 그대로 남습니다. 색과 치수는 스타일과 `ctx.Bind`로 파트에 전달하십시오. 빌드가 그
   값을 트리에 계산해 넣어야 하는 템플릿은 재빌드를 요청합니다:
   `new DelegateControlTemplate<T>(Build) { RebuildOnThemeChange = true, RebuildOnDpiChange = true }`.
3. **교체와 요청된 재빌드는 트리의 소멸 이벤트입니다.** 이전 트리는 detach되고(내부 포커스는
   안전하게 해제) 다음 measure에서 새 트리가 빌드됩니다. 파트의 일시 상태(입력 중 텍스트,
   스크롤 위치 등)는 이때 사라지므로, **유지가 필요한 상태는 파트가 아니라 컨트롤의
   속성(logical)에 있어야 합니다.**

적용 후에는 measure, arrange, render, hit test, 트리 순회가 전부 **템플릿 루트 하나**를
통해 흐르고, 컨트롤의 기존 자체 시각 구현은 실행되지 않습니다.

### <a id="parts"></a>이름 있는 파트

빌드 중 `ctx.Register(name, element)`로 파트에 이름을 붙이고, 컨트롤 구현부는
`OnApplyTemplate`에서 캐시합니다.

```csharp
public class Badge : Control
{
    private TextBlock? _label;

    protected override void OnApplyTemplate()
    {
        _label = GetTemplateChild<TextBlock>("Label");   // 템플릿에 없으면 null
    }
}
```

- `ctx.Get<T>(name)`은 템플릿 저자용(없으면 예외), `GetTemplateChild<T>`는 컨트롤용
  (없으면 null - 템플릿이 그 파트를 생략하는 것을 허용)입니다.
- 같은 이름을 두 번 등록하면 빌드 시점에 예외가 납니다.
- 컨트롤은 `[TemplatePart(name, type, IsRequired = ...)]`로 파트를 선언합니다. 없으면 동작할 수 없는 파트는 `GetRequiredTemplateChild<T>`로 읽으며, 템플릿에 없으면 예외가 납니다. 선언과 다른 형식으로 등록한 파트는 `GetTemplateChild<T>`와 `GetRequiredTemplateChild<T>` 모두에서 예외가 납니다.

#### 상태 속성과 파트의 모양

파트의 보임, 투명도, 사용 가능 여부, 배치는 템플릿이 정합니다. 컨트롤은 근거가 되는 상태를 읽기 전용 속성으로 공개하고, 템플릿이 그 속성을 파트에 바인딩합니다. 바인딩을 빠뜨려도 예외는 나지 않고 파트가 상태를 따라가지 않습니다.

| 컨트롤 | 상태 속성 | 바인딩할 곳 |
|---|---|---|
| `TextBox`, `PasswordBox`, `MultiLineTextBox` | `TextBase.IsPlaceholderVisible` | `PART_PLACEHOLDER`의 `IsVisible` |
| `ComboBox`, `DatePicker` | `DropDownBase.IsPlaceholderVisible` | 템플릿이 만든 자리표시 요소의 `IsVisible` |
| `NumericUpDown` | `IsEditing` | `PART_TEXT_BOX`의 `IsVisible`, 표시 요소의 `Opacity` 또는 `IsVisible` |
| `SplitButton` | `IsPrimaryEnabled` | `PART_PRIMARY_BUTTON`의 `IsEnabled` |
| `NavigationView` | `PaneHostWidth`, `PaneHostMargin` | `PART_PANE_HOST`의 `Width`, `Margin` |
| `NavigationView` | `ContentHostMargin` | `PART_CONTENT_HOST`의 `Margin` |
| `NavigationView` | `IsPaneToggleButtonVisible` | `PART_PANE_TOGGLE`의 `IsVisible` |

파트에 직접 지정한 값은 바인딩보다 우선합니다. 바인딩할 속성에는 초기값을 지정하지 않습니다.

#### 컨트롤이 쓰는 파트 속성

파트가 맡은 역할 자체인 값은 컨트롤이 직접 씁니다. 템플릿이 같은 속성에 값을 지정하거나 바인딩해도 유지되지 않습니다.

| 파트 | 컨트롤이 쓰는 속성 |
|---|---|
| `NumericUpDown.PART_TEXT_BOX` | `Text` |
| `ScrollViewer`의 스크롤바 파트 | 범위, 값, 뷰포트 크기, 이동 단위, 보임 |
| `ColorEditor`의 입력 파트 | 색, 알파, 범위, 값, 텍스트 |
| `PopupOwnerBase.PART_POPUP` | `PlacementTarget`, `SizesToContent`, `CustomPlacement` |
| `Calendar.PART_HEADER_BUTTON` | `Content` |
| `PART_*_HOST` 호스트 파트 | `Child` |

#### 파트 상호작용 계약 (PART_*)

단순 조회를 넘어, 컨트롤이 **약속된 이름의 파트에 자기 동작을 배선**하는 계약이
있습니다. 첫 사례가 `NumericUpDown.PART_TEXT_BOX`입니다: 템플릿이 이 이름으로
TextBox를 등록하면 컨트롤이 편집 파이프라인 전체를 인계합니다 - 값 <-> 텍스트 동기화,
Enter/Escape 커밋/취소, 파트 포커스 진입 시 편집 시작, 포커스 이탈 시 커밋.

```csharp
nud.Template = new DelegateControlTemplate<NumericUpDown>((owner, ctx) =>
{
    var editBox = new TextBox();
    ctx.Register(NumericUpDown.PART_TEXT_BOX, editBox);   // 편집 파이프라인 인계

    var display = new TextBlock();
    ctx.Bind(display, TextBlock.TextProperty, NumericUpDown.DisplayTextProperty);
    ctx.Bind(editBox, TextBox.IsVisibleProperty, NumericUpDown.IsEditingProperty);
    // ...배치 생략...
});
```

- 비편집 표시는 `DisplayText` 읽기 전용 속성(포맷 적용된 값 문자열)을 바인딩합니다.
- 역방향 데이터 흐름(파트 -> 컨트롤)이 필요한 파트가 이 계약의 대상입니다. 단방향
  시각 반영이면 `ctx.Bind`로 충분하고 계약이 필요 없습니다.
- 파트가 등록되지 않으면 해당 기능이 비활성화될 뿐 예외는 없습니다
  (`BeginEdit`가 no-op이 되는 식).

`Expander.PART_HEADER_TOGGLE`도 같은 계약입니다. 이 이름으로 `ToggleButton`을 등록하면 그 `IsChecked`와 확장기의 `IsExpanded`가 양방향으로 따라갑니다. 기본 템플릿의 머리글 행이 이 파트입니다. 파트가 없는 사용자 템플릿에서는 코드나 키보드로만 `IsExpanded`가 바뀝니다.

`ProgressBar.PART_TRACK`과 `ProgressBar.PART_INDICATOR`는 템플릿이 값 로직을 그대로 쓰게 합니다. 템플릿이 트리를 배치한 뒤 컨트롤이 표시 막대를 트랙 폭 안에서 값(미확정이면 이동 구간)의 가로 범위로 한 번 더 배치하고, 세로는 템플릿이 배치한 그대로 둡니다. 표시 막대의 가로 정렬은 `Stretch`로, `Width`는 비워 두어야 그 범위가 적용되며, 템플릿은 표시 막대를 트랙 안에 두고 색만 주면 됩니다. 채움 색은 막대의 `Fill`이므로 보통 `ctx.Bind(indicator, Control.BackgroundProperty, ProgressBar.FillProperty)`로 표시 막대의 `Background`를 묶습니다.

`ScrollBar.PART_TRACK`은 `Track`을 받습니다. 컨트롤이 범위·값·뷰포트·방향을 트랙에 밀어 넣고, 트랙의 `Thumb`이 끌리면 값으로 바꾸며, 트랙의 감소·증가 요소를 누르면(그 요소가 `RepeatButton`이면 그 `Click`으로) `LargeChange`만큼 이동합니다. 트랙은 `Thumb`, `DecreaseElement`, `IncreaseElement`를 배치만 하고 아무것도 그리지 않으므로 모양은 템플릿이 그 요소들에 줍니다. 파트가 없으면 템플릿을 적용한 스크롤바는 휠과 코드로만 움직입니다.

`Slider.PART_TRACK`도 `Track`을 받습니다. 컨트롤이 범위·값·방향을 트랙에 밀어 넣고(세로 슬라이더는 `IsDirectionReversed`를 켜서 최소값이 아래에 옵니다), 트랙의 `Thumb`이 끌리면 값으로 바꾸며, 트랙의 다른 곳을 누르면 값을 그 지점으로 옮기고 놓을 때까지 포인터를 따라갑니다. 채움 색은 슬라이더의 `Fill`이므로 보통 `ctx.Bind(decrease, Control.BackgroundProperty, Slider.FillProperty)`로 감소 요소의 `Background`를 묶습니다. 파트가 없으면 템플릿을 적용한 슬라이더는 키, 휠, 코드로만 값이 바뀝니다.

`SegmentedControl`과 `ButtonGroup`은 항목 컨트롤이므로 `ListBox`와 같이 `ItemsControl.PART_ITEMS_HOST`로 등록한 `Border`가 필요합니다. 컨트롤이 세그먼트 줄을 그 호스트의 `Child`에 넣고 세그먼트의 생성과 선택은 계속 컨트롤이 맡습니다. 세그먼트 줄이 컨트롤 내용의 전부라서 이 파트 없이 템플릿을 적용하면 예외가 납니다. 세그먼트는 각각 `SegmentedItem` 컨테이너에 들어가며, 이 컨테이너가 세그먼트의 배경과 앞쪽 가장자리의 구분선을 그립니다. `SegmentedItem`에 대한 스타일 규칙이나 템플릿으로 배경과 구분선을 바꾸거나 대체할 수 있고, `BorderThickness`를 0으로 주면 구분선이 빠집니다. 세그먼트는 사각형으로 칠하므로, 호스트에 `ClipToBounds = true`를 주어 세그먼트 줄을 호스트의 `CornerRadius`로 자르면 양 끝 세그먼트의 모서리가 둥글게 됩니다. 컨트롤은 호스트 안을 자르지 않습니다.

`TabControl`은 `TabControl.PART_HEADERS_HOST`로 등록한 `Border`가 필요하며, 이 호스트가 탭 헤더 줄과 넘침 버튼을 받습니다. 헤더의 측정·배치·선택은 계속 컨트롤이 맡습니다. 템플릿 어디에든 둔 `ContentPresenter`는 원본을 지정하지 않아도 선택된 탭의 내용을 보여 주고, 탭 내용의 논리 소유자는 계속 `TabControl`입니다.

#### 호스트 파트

자기 작업 요소(행, 텍스트, 스크롤바, 셀)를 직접 배치하는 컨트롤은 `Border` 호스트 파트를 받습니다. 컨트롤은 그 요소들을 담은 영역을 호스트의 `Child`에 넣고, 영역 안에서 측정, 배치, 그리기, 히트 테스트를 계속 맡습니다. 그 바깥은 템플릿이 그립니다. 작업 요소는 템플릿 유무와 관계없이 같은 인스턴스이므로 선택, 스크롤 위치, 편집 상태가 템플릿 교체 뒤에도 유지됩니다. 필수 호스트 파트가 없으면 템플릿 적용 시 예외가 납니다.

| 컨트롤 | 필수 | 선택 |
|---|---|---|
| `ItemsControl`, `SelectingItemsControl`, `ListBox`, `NavigationList`, `TreeView`, `GridView` | `PART_ITEMS_HOST` | |
| `MenuBar`, `ToolBar`, `ContextMenu` | `PART_ITEMS_HOST` | |
| `ScrollViewer` | `PART_CONTENT_HOST` | `PART_VERTICAL_SCROLL_BAR`, `PART_HORIZONTAL_SCROLL_BAR`(`ScrollBar`) |
| `TextBox`, `PasswordBox`, `MultiLineTextBox` | `TextBase.PART_CONTENT_HOST` | `TextBase.PART_PLACEHOLDER` |
| `SyntaxViewer` | `PART_CONTENT_HOST` | |
| `Calendar` | `PART_VIEW_HOST` | `PART_HEADER_BUTTON`, `PART_PREVIOUS_BUTTON`, `PART_NEXT_BUTTON`(`Button`) |
| `NavigationView` | `PART_PANE_HOST`, `PART_CONTENT_HOST` | `PART_PANE_TOGGLE`(`Button`) |

- 스크롤바 파트가 없으면 템플릿을 적용한 `ScrollViewer`는 스크롤은 되지만 막대가 보이지 않습니다. 막대 파트는 뷰어의 범위와 값을 받고 오프셋을 움직입니다.
- 텍스트 상자는 호스트 안에서 자기 `Padding`만큼 글자를 들여 놓습니다. 호스트 `Border`나 그 바깥 요소에 `Padding`을 바인딩하면 글자가 두 번 들어가므로 바인딩하지 않습니다. `MultiLineTextBox`의 스크롤바는 들여 놓지 않고 호스트 가장자리에 둡니다. 템플릿이 만든 자리표시 파트는 `Margin`에 `Padding`을 바인딩해 글자와 같은 자리에 맞춥니다.
- 텍스트 상자의 자리표시 파트는 템플릿이 `IsVisible`을 `TextBase.IsPlaceholderVisible`에 바인딩해 보이고 숨깁니다. 이 속성은 텍스트가 비어 있고 `Placeholder`가 지정된 동안 `true`입니다. 파트가 있으면 텍스트 상자는 자리표시를 직접 그리지 않습니다.
- 달력의 머리글 버튼 파트는 달력의 제목 `TextBlock`을 내용으로 받고, 이전과 다음 파트는 표시 월을 옮깁니다.
- `NavigationView`는 세 파트가 `Grid` 같은 한 패널의 왼쪽 위에 겹쳐 놓이기를 기대합니다. 컨트롤은 창 폭, 열림 상태, 겹침 슬라이드에 따라 정한 배치를 `PaneHostWidth`, `PaneHostMargin`, `ContentHostMargin`으로 공개합니다. 템플릿은 창 호스트의 `Width`와 `Margin`, 내용 호스트의 `Margin`을 이 속성들에, 토글의 `IsVisible`을 `IsPaneToggleButtonVisible`에 바인딩합니다. 바인딩이 없으면 파트가 배치되지 않습니다. 창 구분선은 템플릿이 그립니다.

#### 안쪽 요소의 스타일 이름

컨트롤이 자기 안쪽 요소에 주는 스타일 이름은 그 컨트롤의 공개 필드 `...StyleName`에 있습니다. 앱 스타일 시트에서 같은 이름으로 스타일을 정의하면 그 요소의 모양이 바뀝니다. 요소가 형식 자체로 구분되는 경우는 이름 대신 공개 파트 형식에 타입 규칙을 씁니다([스타일링 3.5](Styling.ko.md) 참고).

| 필드 | 요소 | 스타일 대상 형식 |
|---|---|---|
| `ComboBox.PopupStyleName` | 펼침 목록 | `ListBox` |
| `DatePicker.PopupStyleName` | 펼침 달력 | `Calendar` |
| `ToolBar.ButtonStyleName` | 명령 항목 | `Button` |
| `ToolBar.ToggleButtonStyleName` | 토글 항목 | `ToggleButton` |
| `ToolBar.LabelStyleName` | 글자 항목 | `Label` |
| `ButtonGroup.ButtonStyleName` | 스타일 이름이 없는 항목 버튼 | `Button` |
| `ButtonGroup.ToggleButtonStyleName` | 스타일 이름이 없는 항목 토글 버튼 | `ToggleButton` |
| `NavigationView.ItemStyleName` | pane의 선택 가능한 행 | `ItemContainer` |
| `NavigationList.ItemStyleName` | `ItemContainerStyleName`이 없을 때의 선택 가능한 행 | `ItemContainer` |

`ButtonGroup`과 `ToolBar`는 담은 컨트롤의 `StyleName`을 지정하지 않습니다. 스타일 이름이 없는 그룹 버튼과 툴바 항목은 그 자리의 스타일을 기본 스타일로 받으므로, 앱의 타입 규칙이 그 컨트롤에도 닿고 규칙이 정한 값이 우선합니다. `ButtonGroup.ButtonStyleName`이나 `ToolBar.ButtonStyleName`처럼 그 자리의 이름으로 정의한 스타일은 타입 규칙보다 먼저 선택되어 프레임워크 스타일을 대신하며, 그룹의 `ItemPadding`은 그 아래에서 계속 적용됩니다. `Items`로 툴바 그룹에 넣은 컨트롤은 자기 스타일 이름이 없으면 툴바 스타일을 받습니다.

```csharp
window.StyleSheet.Define(ComboBox.PopupStyleName, () => Style.DeriveFromDefault<ListBox>(
    setters: [Setter.Create(Control.CornerRadiusProperty, 8.0)]));
```

`BuiltInStyles`의 `ComboBoxPopup`, `DatePickerPopup`, `ToolBarButton`, `ToolBarToggleButton`, `ToolBarLabel`은 같은 문자열을 돌려주며 `Obsolete`입니다. 이름 문자열은 바뀌지 않았으므로 문자열로 정의한 스타일은 그대로 동작합니다.

#### 팝업 파트

`ComboBox`, `DatePicker`, `ColorPicker`는 `PopupOwnerBase.PART_POPUP`으로 등록한 `Popup`이 필요합니다. 컨트롤은 팝업의 `IsOpen`을 `IsDropDownOpen`과 양방향으로 바인딩하고 열 때 내용을 채웁니다. 선택 파트 `PART_POPUP_HOST`로 등록한 `Border`는 팝업 내용을 받아 템플릿이 테두리를 씌울 수 있게 합니다. 없으면 내용이 팝업의 `Content`가 됩니다. `ComboBox.PART_CONTENT`(`ContentPresenter`)는 `SelectionBoxItem`을 `SelectionBoxItemTemplate`으로 보여 줍니다.

```csharp
combo.Template = new DelegateControlTemplate<ComboBox>((owner, ctx) =>
{
    var popup = new Popup { Placement = PopupAnchorSide.Below };
    ctx.Register(PopupOwnerBase.PART_POPUP, popup);
    var content = new ContentPresenter { IsHitTestVisible = false };   // 클릭은 드롭다운을 엶
    ctx.Register(ComboBox.PART_CONTENT, content);
    var chrome = new Border { Child = new Grid().Children(content, popup) };
    ctx.BindChrome(chrome);
    return chrome;
});
```

`ToolBar`에는 팝업 파트가 없습니다. 넘침 팝업은 그룹마다, 밴드마다 하나씩 있고 열림 상태는 모델에 있습니다. `ToolBarGroup.IsOverflowOpen`과 `ToolBarBand.IsOverflowOpen`이 팝업을 열고 닫으며, 팝업이 닫히면 툴바가 false를 되써서 양방향 바인딩의 소스도 같은 값을 유지합니다. 스타일과 템플릿은 요소에서 상태를 읽습니다. `ToolBarGroupPlate.IsOverflowOpen`은 넘침이 열린 그룹의 판에서 true이고, `ToolBarGroupPlate.IsOverflowFrame`은 넘침 팝업의 테두리 판에서 true이며, `ToolBarOverflowButton.IsOverflowOpen`은 팝업이 열린 동안 버튼에서 true입니다(버튼은 `Active` 상태도 보고합니다). 팝업 안 항목의 배치와 팝업 위치는 툴바가 정합니다.

```csharp
group.SetBinding(ToolBarGroup.IsOverflowOpenProperty, viewModel.EditOverflowOpen);

new Style(typeof(ToolBarGroupPlate))
{
    Triggers =
    [
        new StateTrigger
        {
            Conditions = [PropertyCondition.When(ToolBarGroupPlate.IsOverflowOpenProperty, true)],
            Setters = [Setter.Create(Control.BorderBrushProperty, accent)],
        },
    ],
};
```

### <a id="presenter"></a>ContentPresenter: logical 슬롯의 투영

`ContentPresenter`는 템플릿 트리 안에서 "여기에 컨트롤의 콘텐츠가 나타난다"를
표시하는 자리입니다.

```csharp
new DelegateControlTemplate<ContentControl>((owner, ctx) =>
    new Border { Child = new ContentPresenter() });
```

- 컨트롤의 `Content`는 계속 **컨트롤의 logical 소유**로 남고, presenter가 그 요소의
  visual 위치를 제공합니다. 즉 `host.Content`는 템플릿과 무관하게 항상 진짜 사용자
  콘텐츠를 돌려줍니다.
- **템플릿에 presenter가 없으면 콘텐츠는 화면에 나타나지 않습니다.** 프레임워크는
  콘텐츠를 임의 위치로 대신 붙여주지 않습니다. 이때도 logical 소유는 유지되므로
  presenter가 있는 템플릿으로 교체하면 다시 나타납니다.

#### 슬롯 매핑 메커니즘

presenter와 컨트롤 속성의 연결은 다음 순서로 일어납니다.

```text
1. 템플릿 빌드가 반환한 트리를 컨트롤에 attach
2. 프레임워크가 그 서브트리를 순회하며 아직 배선되지 않은 모든 ContentPresenter를
   찾아 주인 컨트롤에 연결 (이름 매칭이 아니라 "이 빌드에서 만들어진 presenter" 기준)
3. 각 presenter가 자기 ContentSource가 가리키는 주인 속성 값을 읽어
   visual child로 attach (pull 방식)
```

`ContentSource`는 문자열 이름이 아니라 **속성 디스크립터(`MewProperty<Element?>`)
참조**입니다. 어느 슬롯을 투영할지 형식적으로 지정합니다.

```csharp
var headerPresenter  = new ContentPresenter { ContentSource = HeaderedContentControl.HeaderProperty };
var contentPresenter = new ContentPresenter();   // 기본값: ContentControl.ContentProperty
```

이후 주인 컨트롤의 슬롯 속성이 바뀌면(`host.Content = other` 등), 컨트롤이 해당
속성을 `ContentSource`로 갖는 presenter만 골라 재투영합니다. Header 변경이 Content
presenter를 건드리지 않습니다.

- 슬롯이 다른 presenter 여러 개는 정상 조합입니다(Header + Content 등).
  **같은 슬롯을 두 presenter가 가리키는 구성은 지원하지 않습니다** - 요소는 한 곳에만
  존재할 수 있습니다.
- 투영된 콘텐츠의 정렬은 MewUI의 일반 규칙을 따릅니다: 콘텐츠 요소 자신의
  `HorizontalAlignment`/`VerticalAlignment`가 presenter 슬롯 안에서 적용되고,
  템플릿 저자가 정렬을 지시하려면 presenter 자체에 alignment를 지정합니다.

#### 데이터 모드

`ContentSource`가 없고 주인에게 기본 내용 슬롯도 없는 템플릿의 presenter는 슬롯 대신 자기 `Content`를 보여 줍니다. 요소는 그대로 보이고, 그 밖의 값은 `ContentTemplate`으로 한 번 만든 뷰에 값이 바뀔 때마다 다시 바인딩해 보이며, 템플릿이 없으면 `ToString()`을 담은 `TextBlock`으로 보입니다. 컨트롤이 노출하는 데이터를 보이려면 `ctx.Bind`로 `Content`를 소유자 속성에 연결합니다.

```csharp
var selected = new ContentPresenter { ContentTemplate = itemTemplate };
ctx.Bind(selected, ContentPresenter.ContentProperty, ComboBox.SelectionBoxItemProperty);
```

### <a id="template-binding"></a>템플릿 바인딩 (ctx.Bind)

템플릿 파트는 대개 주인 컨트롤의 속성을 **시각적으로 반영**해야 합니다. `ctx.Bind`가
그 연결입니다: 파트의 속성이 주인 컨트롤의 속성을 따라가는 단방향 바인딩으로,
WPF의 `TemplateBinding`에 대응하는 개념입니다.

```csharp
ctx.Bind(part, targetProperty, sourceProperty);   // 소스는 항상 템플릿의 주인 컨트롤
ctx.Bind(part, property);                         // 양쪽이 같은 속성일 때의 축약형
ctx.Bind(part, targetProperty, sourceProperty, value => /* ... */);   // 파트가 변환된 값을 받음
```

- 연결 시점에 현재 값을 즉시 적용하고, 이후 변경을 계속 전달합니다.
- 기본은 단방향(주인 -> 파트)입니다. 파트가 주인 컨트롤이 노출한 상태의 반영이라는
  의미론이므로, 역방향에 컨트롤 로직이 필요한 파트(예: 편집 텍스트)는 컨트롤 코드가
  `OnApplyTemplate`에서 연결합니다.
- 변환 오버로드는 주인 속성 하나로 파트들을 서로 다르게 움직입니다. 예를 들어 `IsEditing`
  하나로 한 파트는 보이고 다른 파트는 투명하게 합니다.
- 템플릿 해체 시 자동 해제됩니다.
- 주인의 유효 값(상속 값과 스타일 값 포함)을 읽어 바인딩 계층에 씁니다. 바인딩된 값은 파트 자신의 스타일을 덮고, 템플릿이 파트에 직접 지정한 값이 이깁니다. 직접 지정한 값은 사용자가 그 파트에 값을 입력하면 없어집니다.
- `BindingMode.TwoWay`는 파트의 변경을 주인에 되씁니다. 사용자가 파트에 입력한 값과 코드로 파트에 대입한 값은 주인에 직접 입력한 것과 같아서, 앱이 주인에 양방향 바인딩을 걸었다면 뷰모델까지 전달됩니다. 파트의 스타일이나 `SetCurrentValue`가 바꾼 값은 주인의 현재 값만 바꿉니다. 모든 경우에 앱이 주인에 건 바인딩은 유지됩니다. 팝업의 `IsOpen`을 `IsDropDownOpen`에 연결하는 것이 대표적인 예이며, 변환 오버로드는 이때 `convertBack`을 받습니다.
- 스타일 트리거와 트랜지션도 그대로 동작합니다. 트리거는 주인 컨트롤의 속성에 쓰고,
  바인딩이 매 애니메이션 틱을 파트로 전달하므로 색 전환 등이 끊기지 않습니다.

전형적인 사용처가 chrome입니다. 템플릿이 적용된 컨트롤은 **기본 Background/Border를
그리지 않으므로**(시각 전체를 템플릿이 소유해야 재템플릿이 성립), 배경과 테두리는
템플릿 안의 파트가 담당하고 컨트롤 속성에 바인딩합니다. 이 4종 묶음(Background,
BorderBrush, BorderThickness, CornerRadius)은 `ctx.BindChrome` 한 줄로 선언합니다 -
"억제된 chrome을 이 파트가 인수한다"는 뜻입니다:

```csharp
_pathHost.Template = new DelegateControlTemplate<ContentControl>((host, ctx) =>
{
    var chrome = new Border { Child = /* ... */ };
    ctx.BindChrome(chrome);
    return chrome;
});
```

### <a id="default-template"></a>기본 템플릿: 스타일이 공급하는 템플릿

`Template`은 일반 속성이므로 **테마 기본 스타일의 setter로도 공급**할 수 있습니다.
파트들이 실제 컨트롤로 상호작용을 소유하는 조합 컨트롤이 이 방식을 씁니다. 예를 들면
`NumericUpDown`의 편집/스피너 파트, `DropDownButton`의 popup trigger,
`SplitButton`의 분리된 primary/drop-down 동작이 있습니다.

```csharp
// 테마 기본 스타일 안 (프레임워크 내부)
Setter.Create(Control.TemplateProperty, (ControlTemplate?)NumericUpDownTemplate.Instance)
```

- **우선순위는 값 저장소 규칙 그대로**입니다: 로컬 `Template`이 스타일 템플릿을
  이깁니다. 앱은 로컬 대입만으로 기본 룩을 통째로 교체할 수 있습니다.
- **로컬 `Template = null` 명시는 "스타일 템플릿 거부"입니다.** 기본 템플릿 컨트롤은
  자체 그리기 경로가 없으므로 빈 컨트롤이 됩니다(룩리스 컨트롤의 표준 의미론).
- `StyleName`이나 서브트리 `StyleSheet` 타입 규칙으로도 템플릿을 갖는 스타일을 공급할
  수 있으므로, 앱/화면 단위의 룩 변형이 스타일 체계 안에서 성립합니다.
- 부분 이름 스타일이나 타입 규칙은 런타임 타입의 프레임워크 기본 스타일 위에 쌓이므로,
  별도로 지정하지 않은 기본 `Template`은 유지됩니다. 완전 교체할 때만 스타일에
  `OverridesDefaultStyle = true`를 지정하고, 이 컨트롤들에는 새 `Template`도 제공해야 합니다.
- [참조 템플릿](ReferenceTemplates.ko.md)은 `DropDownButton`, `SplitButton`, `NumericUpDown`의 기본 템플릿과 `CheckBox`, `RadioButton`의 모양을 공개 API만으로 다시 만든 것으로, 교체할 때의 출발점입니다.
- 어느 컨트롤이 기본 드로잉이고 어느 컨트롤이 기본 템플릿인지의 기준: **파트가 실제
  컨트롤로 존재해야 상호작용이 성립하는가**. 프리미티브(TextBox, Button, CheckBox 등)는
  드로잉이 본질이라 기본 템플릿을 갖지 않습니다.

### <a id="target-name"></a>이름으로 템플릿 파트 스타일 지정 (TargetName 세터)

주인 컨트롤의 스타일은 그 템플릿이 등록한 요소의 속성을 이름으로 지정할 수 있습니다. `Setter.ForTarget(name, property, value)`는 `name`으로 등록된 요소에 쓰고, 주인 스타일의 트리거에서도 쓸 수 있으므로 파트가 자기 스타일 없이 주인의 상태를 따릅니다.

```csharp
new Style(typeof(SplitButton))
{
    Setters = [Setter.ForTarget(SplitButton.NAME_SEPARATOR, Control.BackgroundProperty, t => t.Palette.ControlBorder)],
    Triggers =
    [
        new StateTrigger
        {
            Match = VisualStateFlags.None,
            Exclude = VisualStateFlags.Enabled,
            Setters = [Setter.ForTarget(SplitButton.NAME_SEPARATOR, Control.BackgroundProperty, t => t.Palette.DisabledText)],
        },
    ],
};
```

`Setter.BindTarget(name, property, source)`는 파트의 속성을 주인 컨트롤의 속성 값으로 유지합니다. `ctx.Bind`와 달리 템플릿이 아니라 스타일에 선언하므로, 템플릿을 바꾸지 않고 추가하거나 상태에 따라 다른 속성을 읽게 할 수 있습니다. `source`는 파트가 아니라 주인 컨트롤의 속성입니다. 값을 따라가는 규칙은 [다른 속성을 따르는 Setter](Styling.ko.md#28-다른-속성을-따르는-setter)와 같습니다.

```csharp
Setter.BindTarget(SplitButton.NAME_SEPARATOR, Control.BackgroundProperty, TextElement.ForegroundProperty, color => color.WithAlpha(128))
```

- 값은 템플릿 트리거 계층에 놓입니다. 파트 자신의 스타일과 템플릿 바인딩보다 위, 파트의 요소 트리거와 파트에 직접 지정한 값보다 아래입니다.
- 현재 템플릿이 등록하지 않은 이름은 건너뛰므로, 한 스타일이 그 파트가 있는 템플릿과 없는 템플릿 모두에 쓰입니다. 등록된 요소에 없는 속성이면 예외가 납니다.
- 전환은 대상 요소의 스타일에서 찾습니다.
- 요소 트리거는 `TargetName` 세터를 가질 수 없습니다.

### <a id="state-parts"></a>상태 파트 패턴: 여러 표현 상태의 전환

상태에 따라 다른 트리를 보여야 하는 컨트롤은 **콘텐츠 교체가 아니라 템플릿 파트의
가시성 토글**로 표현합니다. 파일 다이얼로그 주소창(브레드크럼 <-> 경로 입력)이 실례입니다.

```csharp
// 두 상태가 템플릿 파트로 상주하고, 상태 플래그가 가시성만 토글한다.
_pathHost.Template = new DelegateControlTemplate<ContentControl>((host, ctx) =>
{
    var chrome = new Border
    {
        Child = new Grid().Children(_breadcrumb.CenterVertical(), _pathBox),
    };
    // ...chrome 바인딩 생략...
    return chrome;
});

// 진입: _breadcrumb.IsVisible = false; _pathBox.IsVisible = true; _pathBox.Focus();
// 이탈: 역토글 + 포커스 이동 (숨김은 포커스를 해제하지 않으므로 명시적으로 옮긴다)
```

이 패턴의 이점:

- 전환이 detach를 유발하지 않아 파트 상태(텍스트, 캐럿 등)가 왕복 간 보존됩니다.
- 표현 상태(기계류)가 `Content` 슬롯을 점거하지 않습니다. `Content`는 사용자
  콘텐츠의 자리이지 컨트롤 자신의 표현을 담는 곳이 아닙니다.

주의: 숨김(`IsVisible = false`)은 포커스를 해제하지 않습니다. 포커스를 가진 파트를
숨길 때는 반드시 포커스를 명시적으로 옮기거나 해제해야 합니다.

### <a id="window"></a>Window 템플릿: 커스텀 chrome

`Window`도 ContentControl이므로 같은 방식으로 템플릿을 갖습니다. 자체 타이틀바를
그리는 창이 대표 사례입니다: chrome(타이틀바, 테두리)은 템플릿이 소유하고, 앱
콘텐츠는 `ContentPresenter` 자리로 투영됩니다.

```csharp
public class ChromeWindow : Window
{
    public ChromeWindow()
    {
        Template = new DelegateControlTemplate<ChromeWindow>((window, ctx) =>
        {
            var titleText = new TextBlock().CenterVertical().Margin(8, 0);
            titleText.SetBinding(TextBlock.TextProperty, window, TitleProperty);

            var titleBar = new Border { MinHeight = 32, Child = titleText };
            titleBar.OnMouseDown(e =>
            {
                if (e.Button == MouseButton.Left)
                {
                    window.DragMove();
                    e.Handled = true;
                }
            });

            var chrome = new Border
            {
                BorderThickness = 1,
                Child = new DockPanel().Children(
                    titleBar.DockTop(),
                    new ContentPresenter()),
            };
            ctx.Bind(chrome, Control.BorderBrushProperty);
            return chrome;
        });
    }
}

// 사용하는 쪽은 일반 창과 똑같다: Content는 chrome과 무관하게 앱 콘텐츠의 자리.
var window = new ChromeWindow { Content = appRoot };
```

- `Window.Content`는 어떤 chrome 아래서든 **항상 앱 콘텐츠**입니다. chrome 트리를
  Content에 밀어 넣고 진짜 콘텐츠를 다른 속성으로 우회시키는 구조가 필요 없습니다.
- 최소화/최대화 버튼처럼 창 코드가 레이아웃 전에 만져야 하는 파트가 있다면, 파트를
  생성자에서 필드로 만들고 델리게이트가 캡처하는 인스턴스 전용 템플릿 패턴을
  씁니다("정의와 인스턴스" 절 참고).
- 템플릿 없는 창(기본)은 네이티브 프레임 그대로입니다. WPF와 같은 구도입니다:
  표준 창은 OS chrome, 커스텀 chrome 창만 템플릿이 시각을 소유합니다.

### <a id="logical-visual"></a>logical과 visual: 무엇이 어디에 남는가

| 관계 | 템플릿 없음 | 템플릿 적용 |
|---|---|---|
| `content.LogicalParent` | 컨트롤 | 컨트롤 (불변) |
| `content.Parent` (visual) | 컨트롤 | 템플릿 안의 `ContentPresenter` |
| chrome (배경, 테두리) | 컨트롤이 직접 그림 | 템플릿 파트가 담당 |

- 개발자 도구(`Ctrl/Cmd+Shift+T`)의 Logical Tree 모드는 사용자 소유 구조만 보여주고,
  visual 모드는 logical 소유가 없는 요소(템플릿 파트, presenter 등 기계류)를
  `[TypeName]`으로 표기합니다.

### <a id="pitfalls"></a>주의 사항

- **정의에 요소를 저장하지 마십시오.** `Build`가 매번 새 트리를 만들어야 합니다.
  (인스턴스 전용 템플릿은 예외 패턴이며 재사용 불가를 감수하는 선택입니다.)
- **기계류를 `Content`에 넣지 마십시오.** 컨트롤 자신의 표현(chrome, 상태별 트리)은
  템플릿 소유입니다. `Content`는 밖에서 주입되는 사용자 콘텐츠의 자리입니다.
- **chrome 억제를 기억하십시오.** 템플릿을 붙였는데 배경/테두리가 사라졌다면, 그
  시각을 템플릿 파트로 옮기고 `ctx.Bind`로 연결해야 한다는 신호입니다.
- **파트 조회는 `OnApplyTemplate` 이후에만 유효합니다.** 빌드는 lazy이므로 생성자
  시점에는 파트가 없습니다.
- **visual root는 하나입니다.** 템플릿 밖의 요소를 별도 경로로 그리거나 순회하는
  구현은 만들지 마십시오.

### <a id="migration"></a>이전 버전과 달라진 점

| 이전 | 현재 |
|---|---|
| `ctx.Bind`가 주인의 저장값을 읽어 로컬 값으로 씀 | 주인의 유효 값(상속, 스타일 값 포함)을 읽어 바인딩 계층에 씁니다. 바인딩 전까지는 파트의 스타일이 적용되고, 파트에 직접 지정한 값이 이깁니다 |
| `Popup.ShowAt`, `Popup.MoveTo` | 삭제. `PlacementTarget`, `Placement`, `PlacementRect`, `IsOpen`을 지정하고, 배치된 사각형은 `PlacedBounds`입니다 |
| 읽기 전용 `Popup.IsOpen` | 쓰기 가능하고 기본 양방향입니다. 창이 없을 때 연 팝업은 창에 연결될 때 열립니다 |
| 시각 자식인 `Popup.Content` | 논리 자식만입니다. 팝업은 자리를 차지하지 않고, 내용은 열린 동안 팝업 표면에 보입니다 |
| `ContextMenu.ShowAt` | 삭제. `Show`나 `PlacementTarget`과 `IsOpen`을 씁니다 |
| `IPopupOwner` | 삭제. `Popup.Closed`나 `ContextMenu.Closed`를 받습니다 |
| `SystemBackdrop` 형식의 `ContextMenu.SystemBackdrop` | `SystemBackdrop?`. null이면 자신을 연 팝업이나 창의 `PopupSystemBackdrop`을 따릅니다 |
| 팝업 없는 `ComboBox`, `DatePicker`, `ColorPicker` 사용자 템플릿 | `PART_POPUP`이 필수입니다 |
| `DropDownBase.MeasureHeader`, `RenderHeaderContent`, `ArrowForeground` 등 헤더 훅 | 삭제. 헤더는 기본 템플릿이며, 바꾸려면 템플릿을 교체합니다 |
| 호스트 파트 컨트롤(항목 컨트롤, `ScrollViewer`, 텍스트 상자, `Calendar`, `NavigationView`, 메뉴, `ToolBar`)의 템플릿은 만들어지지만 쓰이지 않음 | 템플릿이 쓰이고 호스트 파트가 필수입니다 |
| `Expander`가 머리글을 직접 그림 | 기본 템플릿입니다. 머리글 행은 `PART_HEADER_TOGGLE`이고, `Template = null`이면 화살표 없이 기반 머리글과 내용 배치만 남습니다 |
