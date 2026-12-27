# 스타일링

MewUI의 스타일링 시스템은 코드 기반, AOT 친화적인 재사용 가능한 시각적 커스터마이징을 제공합니다.

---

## 1. 개요

MewUI 스타일링 시스템의 설계 원칙:

- **코드 기반**: 스타일은 C# 객체와 타입드 setter — XML이나 CSS 아님
- **AOT 친화**: 리플렉션 없음 — 제네릭 인터페이스와 static 람다
- **선언적**: 상태 기반 시각 효과는 `StateTrigger`로 정의, 이벤트 핸들러 불필요
- **조합 가능**: `BasedOn`으로 스타일 상속, `StyleSheet`로 컨테이너 범위 적용

### 값 해결 우선순위

```
Animation 값 (전환 진행 중)
  ↓ 유효 소스에 애니메이션이 없는 경우
Local 값 (control.Background = ...)
  ↓ 설정되지 않은 경우
ElementTrigger 값
  ↓ 해당 속성을 제공하는 element trigger가 없는 경우
TemplateTrigger 값 (템플릿 소유자 스타일의 TargetName setter)
  ↓ 이 템플릿 파트를 대상으로 하는 소유자 스타일이 없는 경우
Binding 값
  ↓ 해당 속성을 제공하는 binding이 없는 경우
Style 값 (매칭되는 StateTrigger, 그 다음 base setter)
  ↓ 두 스타일 레이어 모두 해당 속성을 제공하지 않는 경우
상속 값 (부모 체인)
  ↓ 상속되지 않는 경우
기본값
```

### 스타일 해결 우선순위

```
애플리케이션 스타일 (최고 우선순위):
  StyleName 지정   → 가장 가까운 이름 기반 스타일
  StyleName 미지정 → 가장 가까운 타입 기반 규칙
  (두 선택 방식은 상호 배타적)
    ↓ 애플리케이션 스타일이 제공하지 않은 값
컨트롤의 런타임 타입에 가장 가까운 프레임워크 DefaultStyle
    ↓ 두 스타일 레이어 모두 제공하지 않은 값
상속값 또는 속성 기본값
```

프레임워크 기본 스타일과 선택된 애플리케이션 스타일은 같은 `Style` 값 소스 안의 두 레이어를 구성합니다. 두 레이어의 선언은 아래 순서로 적용되고, 같은 속성에서는 뒤의 선언이 앞의 선언을 대체합니다.

1. 프레임워크 기본 스타일의 setter.
2. 프레임워크 기본 스타일의 트리거 가운데 속성 조건이나 `OnBackdrop`만 쓰는 트리거.
3. 애플리케이션 스타일의 setter.
4. 프레임워크 기본 스타일의 상태 트리거(`Hot`, `Pressed`, `Selected`, 비활성 상태 등).
5. 애플리케이션 스타일의 트리거.

따라서 애플리케이션 스타일이 `Background`만 지정해도 기본 스타일의 hover, pressed, 비활성 모양은 그대로 남고, 방향 같은 속성에 따라 달라지는 기본값은 애플리케이션 스타일의 setter가 이깁니다. 상태의 값을 바꾸려면 그 상태의 트리거를 선언합니다. 한 레이어 안에서는 매칭된 트리거가 항상 setter를 이깁니다. Transition은 애플리케이션 스타일에서 먼저 찾고, 없을 때 프레임워크 기본 스타일을 조회합니다.

---

## 2. Style

`Style`은 컨트롤 타입에 대한 기본 속성값, 상태별 트리거, 전환 애니메이션을 정의합니다.

### 2.1 기본 스타일

```csharp
var flatButtonStyle = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Create(Control.BackgroundProperty, Color.Transparent),
        Setter.Create(Control.BorderThicknessProperty, 0.0),
    ],
};
```

### 2.2 테마 반응 Setter

Setter에 `Func<Theme, T>`를 사용하면 현재 테마에 따라 동적으로 값이 결정됩니다. 스타일 인스턴스는 한 번만 생성되고 공유됩니다 — 테마 변경 시 재생성 불필요.

```csharp
var accentButton = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent),
        Setter.Create(TextElement.ForegroundProperty, (Theme t) => t.Palette.AccentText),
        Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.Accent),
    ],
};
```

### 2.3 StateTrigger

트리거는 컨트롤의 시각 상태가 매칭될 때 조건부로 setter를 적용합니다. 같은 속성에 대해 base setter를 override하며, 프레임워크 기본 스타일의 상태 트리거는 애플리케이션 스타일의 base setter도 override합니다(스타일 해결 우선순위 참고).

자주 쓰는 세 가지 경우는 다음과 같습니다.

```csharp
// 1. 값 하나만 변경. hover, pressed, 비활성은 기본 모양을 유지합니다.
var tinted = new Style(typeof(Button))
{
    Setters = [Setter.Create(Control.BackgroundProperty, Color.FromRgb(232, 240, 255))],
};

// 2. 상태의 값까지 변경: 그 상태의 트리거를 선언합니다.
// 버튼을 누르는 동안에도 Hot이 매칭되므로, 뒤에 Pressed 트리거가 없으면 누른 상태에도 이 값이 보입니다.
var tintedHot = new Style(typeof(Button))
{
    Setters = [Setter.Create(Control.BackgroundProperty, Color.FromRgb(232, 240, 255))],
    Triggers =
    [
        new StateTrigger
        {
            Match = VisualStateFlags.Hot,
            Setters = [Setter.Create(Control.BackgroundProperty, Color.FromRgb(210, 225, 255))],
        },
    ],
};

// 3. 모든 상태에서 값 고정: 조건이 없는 트리거는 항상 매칭됩니다.
var fixedBackground = new Style(typeof(Button))
{
    Triggers =
    [
        new StateTrigger { Setters = [Setter.Create(Control.BackgroundProperty, Color.Transparent)] },
    ],
};
```

```csharp
var accentButton = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent),
        Setter.Create(TextElement.ForegroundProperty, (Theme t) => t.Palette.AccentText),
    ],
    Triggers =
    [
        new StateTrigger
        {
            Match = VisualStateFlags.Hot,
            Setters = [Setter.Create(Control.BackgroundProperty,
                (Theme t) => t.Palette.Accent.Lerp(t.Palette.WindowBackground, 0.15))],
        },
        new StateTrigger
        {
            Match = VisualStateFlags.Pressed,
            Setters = [Setter.Create(Control.BackgroundProperty,
                (Theme t) => t.Palette.Accent.Lerp(t.Palette.WindowBackground, 0.25))],
        },
        new StateTrigger
        {
            Match = VisualStateFlags.None,
            Exclude = VisualStateFlags.Enabled,
            Setters = [
                Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ButtonDisabledBackground),
                Setter.Create(TextElement.ForegroundProperty, (Theme t) => t.Palette.DisabledText),
            ],
        },
    ],
};
```

사용 가능한 플래그: `Enabled`, `Hot`, `Focused`, `Pressed`, `Checked`, `Indeterminate`, `Active`, `Selected`, `ReadOnly`.

#### 속성 값 조건

`Conditions`는 컨트롤 자신의 속성 값과 비교합니다. 트리거는 플래그와 모든 조건이 맞을 때만 적용되고, 조건 속성이 바뀌면 지역 값, 바인딩, 스타일, 상속 중 어디서 바뀌었든 다시 평가됩니다. 조건은 같은지만 비교합니다.

```csharp
var slider = new Style(typeof(Slider))
{
    Setters = [Setter.Create(Control.TemplateProperty, (ControlTemplate?)HorizontalSliderTemplate)],
    Triggers =
    [
        new StateTrigger
        {
            Conditions = [PropertyCondition.When(Slider.OrientationProperty, Orientation.Vertical)],
            Setters = [Setter.Create(Control.TemplateProperty, (ControlTemplate?)VerticalSliderTemplate)],
        },
    ],
};
```

스타일의 setter는 트리거가 비교하는 속성도 정할 수 있고, 트리거는 그 값과 비교합니다. 트리거의 setter는 같은 스타일 사슬의 트리거가 비교하는 속성을 대상으로 할 수 없으며, 이 경우 스타일을 처음 쓸 때 예외가 납니다. 바인딩을 거쳐 트리거들이 서로의 조건을 계속 바꾸면 한 번의 갱신에서 정해진 횟수까지만 다시 계산하고, 요소는 그때의 모양으로 남습니다. 포인터나 포커스처럼 속성이 아닌 상태에는 플래그를, 속성으로 표현되는 상태에는 조건을 씁니다.

#### 컨트롤이 정의한 상태

컨트롤은 `VisualStateFlags` 밖의 자기 상태를 알릴 수 있고, 트리거는 `MatchCustom`, `ExcludeCustom`으로 그 상태에 일치합니다. 컨트롤은 `[CustomVisualStates(typeof(TStates))]`로 비트에 이름을 붙이며, `TStates`는 `uint` 기반 플래그 열거형입니다. `CalendarCell`은 `CalendarCellStates`(`Today`, `OtherMonth`, `DayOfWeek`)를 씁니다:

```csharp
sheet.Define<CalendarCell>(Style.DeriveFromDefault<CalendarCell>(
    triggers:
    [
        new StateTrigger
        {
            MatchCustom = (uint)CalendarCellStates.Today,
            Setters = [Setter.Create(Control.BorderBrushProperty, t => t.Palette.Error)],
        },
    ]));
```

### 2.4 Transition

Transition은 상태 간 속성 변경을 애니메이션합니다 (예: hover 색상 전환).

```csharp
var style = new Style(typeof(Button))
{
    Transitions =
    [
        Transition.Create(Control.BackgroundProperty),
        Transition.Create(Control.BorderBrushProperty),
        Transition.Create(TextElement.ForegroundProperty),
    ],
    Setters = [...],
    Triggers = [...],
};
```

Transition은 화면에 표시된 모양이 바뀔 때 실행됩니다. 요소가 창에 추가된 뒤 창이 update pass를 한 번 마칠 때까지 정해지는 값은 요소의 첫 모양이므로 애니메이션 없이 바로 표시됩니다. 목록의 행이 다른 항목을 표시하게 될 때도 새 항목의 값이 바로 표시되고, 같은 항목을 표시하는 동안 바뀐 값만 애니메이션합니다. 행이 같은 항목인지는 항목 자체로 비교하며, `ItemsView.Create`에 `keySelector`를 넘겼으면 키로 비교합니다.

요소의 `Transitions` 속성에 지정한 Transition도 같은 규칙을 따릅니다. 요소가 나타날 때부터 애니메이션하려면 창의 `Loaded` 처리기처럼 첫 표시가 끝난 시점에 값을 바꿉니다.

### 2.5 BasedOn

스타일은 다른 스타일을 상속할 수 있습니다. 파생 스타일의 setter/trigger가 같은 속성에 대해 base를 override합니다.

```csharp
// 재사용 가능한 애플리케이션 스타일 상속
var myButton = new Style(typeof(Button))
{
    BasedOn = sharedButtonStyle,
    Setters =
    [
        // 필요한 것만 override — 나머지는 sharedButtonStyle에서 상속
        Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent),
    ],
};
```

`BasedOn`은 한 레이어 안에서 스타일을 합성합니다. 이와 별개로 일반 이름 스타일이나
타입 규칙 스타일은 컨트롤의 런타임 타입에 가장 가까운 프레임워크 기본 스타일 위에
자동으로 쌓입니다. `BasedOn = Style.ForType<T>()`도 계속 지원하지만 보통은 불필요합니다.
런타임 레이어가 선택한 것과 같은 기본 스타일을 지정해도 한 번만 적용됩니다.

### 2.6 프레임워크 기본 스타일 완전 교체

애플리케이션 스타일이 완전한 룩을 제공하고 프레임워크의 기본 setter, trigger,
transition을 하나도 이어받지 않아야 한다면 `OverridesDefaultStyle = true`를 지정합니다.
이 스타일 자체의 `BasedOn` 체인은 그대로 적용됩니다.

컨트롤의 템플릿과 색을 전부 바꾸는 스타일에 사용합니다. 기본 모양의 상태 값이 하나도 비치지 않으며, 스타일은 템플릿이 그리는 값을 `MinHeight`, `Padding` 같은 치수까지 모두 직접 지정합니다. 이런 스타일은 `new Style(typeof(T))`로 만듭니다. `Style.DeriveFromDefault<T>`로 만든 스타일은 기본 스타일을 기반으로 하므로 기본값을 계속 이어받습니다.

```csharp
var looklessButton = new Style(typeof(Button))
{
    OverridesDefaultStyle = true,
    Setters =
    [
        Setter.Create(Control.TemplateProperty, (ControlTemplate?)myButtonTemplate),
    ],
};
```

이 옵션은 컨트롤이 아니라 `Style`에 있습니다. 따라서 `StyleName`, 타입 규칙, 프레임워크
코드 중 어떤 경로로 스타일을 선택해도 동일하게 동작합니다. 기본 템플릿이 시각 요소를
제공하는 컨트롤(예: `NumericUpDown`, `DropDownButton`, `SplitButton`)을 완전히 교체할 때는
새 스타일이 `Template`을 제공해야 하며, 그렇지 않으면 룩이 없는 컨트롤이 됩니다.

### 2.7 Unset (스타일 값 되돌리기)

스타일 레이어링은 가산적입니다. 위 스타일은 보통 아래 값을 override하지만 제거하지는 않습니다. `Setter.Unset(property)`가 그 빈틈을 메웁니다. 선언된 지점에서 현재 Style 티어 후보를 제거하여, 어떤 스타일 레이어도 해당 속성을 설정하지 않은 것처럼 상속값(상속이 없으면 타입 기본값)으로 되돌립니다. CSS `unset`과 같은 의미입니다.

```csharp
// base의 chrome(배경, 테두리 등)는 유지하되 폰트만 앰비언트/상속값을 따르게 함
var menuDropDown = new Style(typeof(ContextMenu))
{
    Setters =
    [
        Setter.Unset(TextElement.FontFamilyProperty),
        Setter.Unset(TextElement.FontSizeProperty),
        Setter.Unset(TextElement.ForegroundProperty),
    ],
};
```

스코프:

- 해당 속성에 대해 아래 프레임워크 기본 레이어에서 이어받은 값까지 포함한 **Style 티어 전체**를 비웁니다. 더 높은 지속 소스(`Local`, `ElementTrigger`, `Binding`)는 건드리지 않습니다. 뒤에서 매칭되는 애플리케이션 trigger는 해당 속성을 다시 설정할 수 있습니다.
- 상속 속성(`Foreground`, `Font*`)이면 조상에서 상속된 값으로 복귀하고, 조상에 값이 없으면 타입 기본값(`OverrideDefaultValue` 포함)으로 복귀합니다.
- 중첩 `BasedOn` 체인에서는 더 파생된 레벨의 Unset이 아래 base setter를 이기고, 더더욱 파생된 레벨은 그 속성을 다시 set할 수 있습니다.
- `Unset`은 base setter와 trigger setter 모두에 사용할 수 있습니다. Trigger 안에서는 해당 trigger가 매칭되는 동안만 적용되며, 뒤의 활성 선언이 속성을 다시 설정할 수 있습니다.

### 2.8 다른 속성을 따르는 Setter

`Setter.Bind(property, source)`는 컨트롤의 속성 하나를 같은 컨트롤의 다른 속성 값으로 유지합니다. 세 번째 인자로 변환 함수를 넘기면 읽은 값에서 계산한 값을 씁니다.

```csharp
var outlineButton = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Bind(Control.BorderBrushProperty, TextElement.ForegroundProperty, color => color.WithAlpha(128)),
    ],
};
```

위 스타일의 테두리색은 글자색이 로컬 값, 트리거, 상속, 테마 가운데 무엇으로 바뀌든 따라갑니다. 값을 읽는 곳은 항상 스타일이 지정된 컨트롤 자신입니다. 스타일은 컨트롤에 대한 참조를 갖지 않으므로 여러 컨트롤이 함께 쓸 수 있습니다.

- 우선순위는 `Setter.Create`와 같습니다. 로컬 값, 바인딩, 같은 속성을 정하는 활성 트리거가 있으면 가려집니다. 트리거의 `Setters`에도 쓸 수 있습니다. 요소에 직접 지정하는 `ElementTrigger`에서도 쓸 수 있습니다.
- 단방향입니다. 컨트롤의 값을 바꿔도 읽은 속성은 바뀌지 않습니다.
- 읽는 속성이 애니메이션 중이면 매 프레임 함께 움직입니다. 설정하는 속성에 Transition이 따로 있으면 읽는 속성의 최종 값까지 그 Transition으로 한 번 애니메이션합니다.
- 읽는 속성은 스타일의 대상 형식이 가진 속성이거나 상속되는 속성이어야 합니다.
- 스타일의 Setter가 서로를 읽어 순환하면 스타일을 처음 쓸 때 `InvalidOperationException`이 발생합니다. 트리거의 Setter는 동시에 활성화될 수 있는 것으로 보고 검사합니다.

컨트롤 템플릿의 파트가 컨트롤의 속성을 따르게 하려면 `Setter.BindTarget`을 씁니다. [이름으로 템플릿 파트 스타일 지정](ControlTemplate.ko.md#target-name)을 참고하세요.

---

## 3. StyleSheet

`StyleSheet`는 이름 기반 스타일과 타입 기반 스타일 규칙을 모두 지원하는 스타일 레지스트리입니다. 모든 `FrameworkElement`(일반적으로 `Window`)에 연결할 수 있습니다.

1. **이름 기반 스타일**: `StyleName`이 설정된 컨트롤은 부모 체인에서 가장 가까운 `StyleSheet`에서 이름으로 조회합니다.
2. **타입 기반 규칙**: 명시적 `StyleName` 없이 타입으로 자동 매칭합니다.

### 3.1 이름 기반 스타일

```csharp
// Window에 정의 (이름 기반 스타일은 팩토리를 받아 최초 조회 시 생성)
window.StyleSheet = new StyleSheet();
window.StyleSheet.Define("accent-button", () => accentButton);
window.StyleSheet.Define("flat-button", () => flatButtonStyle);

// 컨트롤에 적용
var btn = new Button { StyleName = "accent-button" };
btn.Content("Save");
```

`StyleName`이 설정되면 자기 자신부터 부모 체인을 올라가며 각 `FrameworkElement`의 `StyleSheet`에서 해당 이름을 조회합니다. 부모 체인에서 찾지 못하면 `Application.StyleSheet`를 마지막으로 조회합니다. 그래도 이름을 찾지 못했을 때 타입 규칙으로 fallback하지는 않습니다. 컨트롤이 연결되어 모든 scope가 확정된 뒤에는 찾지 못한 이름과 조회한 scope를 포함한 오류가 발생합니다.

### 3.2 타입 기반 규칙

```csharp
var toolbar = new StackPanel().Horizontal().Spacing(4);
toolbar.StyleSheet = new StyleSheet();
toolbar.StyleSheet.Define<Button>(flatButtonStyle);

// toolbar 내의 모든 Button에 flatButtonStyle 자동 적용
toolbar.Add(new Button().Content("Cut"));
toolbar.Add(new Button().Content("Copy"));
toolbar.Add(new Button().Content("Paste"));
toolbar.Add(new CheckBox().Content("Bold")); // 영향 없음 — Button만 매칭 대상
```

타입 매칭은 정확한 타입을 먼저, 그 다음 부모 타입을 매칭합니다. `Define<Button>(style)`은 `Button`과 그 하위 클래스에 적용됩니다.

타입 규칙은 `StyleName`이 지정되지 않았을 때만 조회합니다. 따라서 이름 스타일과 타입
규칙은 암시적으로 병합되지 않습니다. 이름 스타일이 다른 애플리케이션 스타일을
의도적으로 확장해야 한다면 `BasedOn`을 사용합니다.

### 3.3 중첩 StyleSheet

내부 StyleSheet가 같은 타입에 대해 외부를 override합니다. 다른 타입은 독립적으로 버블링됩니다.

```csharp
// 외부: 모든 Button을 flat으로
outerPanel.StyleSheet = new StyleSheet();
outerPanel.StyleSheet.Define<Button>(flatButtonStyle);

// 내부: 여기서는 Button을 accent로
innerPanel.StyleSheet = new StyleSheet();
innerPanel.StyleSheet.Define<Button>(accentButtonStyle);

// 결과:
// outerPanel > Button → flat
// innerPanel > Button → accent
// outerPanel > CheckBox → 영향 없음 (타입 규칙 없음)
```

### 3.4 스타일 대상

모든 `FrameworkElement`가 스타일, `StyleName`, 타입 규칙을 받습니다. `Template`은 계속 `Control`만 받습니다. `TextBlock`, `Image`, 도형, 패널, `GlyphElement`도 이름 스타일, 타입 규칙, 트리거, 전환, 테마 규칙을 컨트롤과 같이 따릅니다.

```csharp
window.StyleSheet.Define<TextBlock>(new Style(typeof(TextBlock))
{
    Setters = [Setter.Create(TextElement.FontSizeProperty, 13.0)],
});
```

- setter는 요소 형식 사슬의 속성이나 상속 속성을 대상으로 할 수 있으므로, 패널이나 `GlyphElement`에도 `TextElement.ForegroundProperty`를 줄 수 있습니다.
- `Control`이 아닌 요소가 알리는 상태는 `Enabled`, `Hot`, `Focused`, `FocusVisible`뿐입니다. 다른 플래그나 컨트롤 정의 상태를 쓰는 트리거는 일치하지 않습니다.
- WPF와 같이 스타일의 `Foreground`가 상속 값보다 우선합니다. `TextBlock` 규칙은 컨테이너가 내려주는 글자색을 그 규칙이 닿는 텍스트 블록에서 덮습니다.

#### 타입 규칙이 닿는 범위

컨트롤이 만든 요소(템플릿, 항목 템플릿, 데이터 템플릿, 문자열 내용, 컨트롤이 직접 만든 자식)는 그 컨트롤을 `TemplatedParent`로 기록합니다. 이런 요소의 타입 규칙은 요소부터 `TemplatedParent`까지(소유자의 `StyleSheet` 포함)만 찾고 앱과 창의 `StyleSheet`는 찾지 않습니다. `TemplatedParent`가 없는, 앱이 쓴 요소는 이전처럼 모든 범위를 찾습니다.

| 요소 | 타입 규칙을 찾는 범위 | 이름 스타일을 찾는 범위 |
|---|---|---|
| `Control` | 앱까지 | 앱과 프레임워크 |
| `TemplatedParent`가 없는 비`Control` | 앱까지 | 앱과 프레임워크 |
| `TemplatedParent`가 있는 비`Control` | 요소부터 `TemplatedParent`까지 | 앱과 프레임워크 |

그래서 앱의 `TextBlock` 규칙은 버튼 글자, 목록 항목 글자, 툴팁 글자를 바꾸지 않고, 선택된 행이나 비활성 컨트롤이 상속으로 내려주는 글자색도 유지됩니다. 이런 글자를 바꾸려면 `StyleName`이나 템플릿 안의 `StyleSheet`, 소유자 스타일의 `TargetName` 세터([컨트롤 템플릿](ControlTemplate.ko.md#target-name) 참고), 앱 전체라면 상속 속성을 씁니다. 앱이나 확장의 컨트롤이 템플릿 없이 코드로 만든 자식은 기록되지 않아 타입 규칙이 닿습니다.

### 3.5 내장 컨트롤의 파트 스타일

타입 규칙과 이름 스타일이 닿도록 다음 파트 형식을 공개합니다: `TabHeaderButton`, `MenuRow`, `MenuBarRow`, `CalendarCell`, `GridViewColumnHeader`, `ToolBarGroupPlate`, `ToolBarOverflowButton`, `ToolBarDropIndicator`. 소유 컨트롤이 만들며(생성자는 internal), `TabHeaderButton.IsSelected`, `GridViewColumnHeader.SortDirection` 같은 읽기 전용 상태를 노출합니다. `ToolBarGroupPlate`는 툴바 그룹 뒤와 오버플로 팝업 테두리를 그리고, 그립 점은 그 `BorderBrush`를 씁니다. 읽기 전용 `IsOverflowOpen`과 `IsOverflowFrame`으로 넘침이 열린 그룹과 팝업 테두리를 속성 조건에서 구분합니다. `ToolBarOverflowButton`은 그룹이나 밴드가 잘린 것을 보여 주는 버튼이며, 팝업이 열린 동안 `Active` 상태를 보고합니다. `ToolBarDropIndicator`는 끌고 있는 툴바 그룹이 놓일 자리의 표시이며, `Background`와 `CornerRadius`로 색과 모서리를 정합니다. `GridViewColumn.HeaderTemplate`은 열 헤더의 내용을 바꿉니다. `SegmentedItem`은 `SegmentedControl`과 `ButtonGroup`의 항목 컨테이너이며, 이 형식에 대한 타입 규칙으로 세그먼트의 배경과 구분선(`BorderBrush`, `BorderThickness`)을 정합니다. `ButtonGroup`이 만드는 버튼은 이름 스타일 `ButtonGroup.ButtonStyleName`과 `ButtonGroup.ToggleButtonStyleName`을 받습니다. 컨트롤이 안쪽 요소에 주는 스타일 이름 전체는 [컨트롤 템플릿](ControlTemplate.ko.md)의 "안쪽 요소의 스타일 이름"에 있습니다.

```csharp
grid.StyleSheet = new StyleSheet();
grid.StyleSheet.Define<GridViewColumnHeader>(Style.DeriveFromDefault<GridViewColumnHeader>(
    setters: [Setter.Create(Control.BackgroundProperty, t => t.Palette.ContainerBackground)]));
```

### 3.6 부착 배치 값

`Grid.RowProperty`, `ColumnProperty`, `RowSpanProperty`, `ColumnSpanProperty`, `DockPanel.DockProperty`, `Canvas`의 위치 속성은 부착 `MewProperty`입니다. setter, 트리거, 바인딩으로 요소의 자리를 정할 수 있고, 값이 바뀌면 패널이 다시 배치합니다.

```csharp
window.StyleSheet.Define("side-panel", () => new Style(typeof(Border))
{
    Setters = [Setter.Create(Grid.ColumnProperty, 1), Setter.Create(Grid.RowSpanProperty, 2)],
});
```

---

## 4. 속성 값 소스

각 속성 값에는 우선순위를 결정하는 소스가 있습니다:

| 소스 | 우선순위 | 설명 |
|------|----------|------|
| `Local` | 최고 | 요소에 직접 설정 (예: `button.Background = Color.Red`) |
| `ElementTrigger` | 더 높음 | 요소에 직접 선언된 trigger가 설정 |
| `Binding` | 높음 | binding이 제공하는 현재 값 |
| `Style` | 중간 | 애플리케이션/기본 setter와 매칭되는 `StateTrigger`의 최종 후보 |
| `Inherited` | 낮음 | 부모에서 상속 (예: `Window`의 `Foreground`) |
| `Default` | 최저 | 속성의 기본값 |

Animation은 현재 유효한 소스 위에 값을 일시적으로 표시합니다. 따라서 표 안의 지속적인
후보 소스와는 별도의 overlay입니다.

### Local 값과 트리거

속성에 `Local` 값이 있으면 element trigger와 스타일 후보는 유지되지만 가려집니다. `ClearLocalValue`로 Local 값을 지우면 다음 후보가 다시 드러납니다.

바인딩은 규칙이 다릅니다. 한 속성에 바인딩과 Local 값은 함께 있을 수 없습니다. TwoWay로 바인딩한 속성에 대입하면(`SetValue`와 CLR 속성 setter) 값이 소스에 쓰이고 바인딩은 유지됩니다. 이 값은 Local이 아니라 `Binding`에 속하므로, 같은 속성을 정하는 element trigger가 있으면 가려집니다. OneWay로 바인딩한 속성에 대입하면 바인딩이 제거되고 Local 값이 됩니다. `SetBinding`은 Local 값을 제거합니다. `ClearLocalValue`로는 제거된 바인딩이 돌아오지 않으며, 바인딩을 되살리려면 `SetBinding`을 다시 호출합니다.

```csharp
var btn = new Button().Content("빨간 버튼");
btn.Background = Color.Red; // Local 값 — hover 트리거가 변경하지 않음
```

### Foreground와 폰트 상속

`Foreground`, `FontFamily`, `FontSize`, `FontWeight`는 텍스트를 갖는 요소의 기반 클래스인 `TextElement`(`Control`의 상위)에 `Inherits` 플래그로 선언됩니다. `Window` 기본 스타일이 이들을 설정하고, 모든 자손이 트리를 따라 상속받습니다. 개별 컨트롤은 기본 스타일에서 이들을 설정하지 않습니다. Button, TextBox 등 특정 컨트롤의 disabled 트리거만 `Foreground`를 `DisabledText`로 override합니다.

---

## 5. 테마 통합

스타일은 `Func<Theme, T>` setter를 사용하여 테마 변경에 자동으로 반응합니다:

```csharp
// 이 스타일은 Light/Dark 모두에서 재생성 없이 동작
Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.ButtonFace)
```

테마 변경 시:
1. 각 컨트롤에서 `ResolveAndApplyStyle()` 재실행
2. 같은 `Style` 인스턴스 재사용 (스타일은 static/공유)
3. `ResolveValue(newTheme)`이 새 팔레트에서 색상 생성
4. Transition이 색상 변경을 부드럽게 애니메이션

테마 변경은 창의 콘텐츠와 함께 창이 보여 주는 오버레이, 열린 팝업, 어도너의 모든 하위 요소에 한 번씩 전달됩니다.

### Style.ForType

스타일이 전역 공유(테마별 아님)이므로 정적으로 참조 가능:

```csharp
// Theme 인스턴스 불필요
var baseStyle = Style.ForType<Button>();
```

실제 기본 스타일 객체를 명시적으로 합성하거나 조사할 때 이 API를 사용합니다. 일반적인
부분 애플리케이션 스타일은 런타임 기본 스타일을 자동으로 이어받습니다.

## 6. 교체 의미론에서 마이그레이션

이제 이름 스타일과 타입 규칙은 지정하지 않은 프레임워크 기본값을 보존합니다. `Control`
자체에서 새로 이어받는 범위는 현재 `CornerRadius`와 `BorderThickness`뿐이지만, 더 풍부한
컨트롤 기본 스타일에서는 템플릿, padding, 색상, trigger, transition도 이어받을 수
있습니다. 기존 스타일이 이 값을 전부 지우려는 목적이었다면
`OverridesDefaultStyle = true`를 추가하고, 기본 템플릿 컨트롤의 `Template`을 비롯해 필요한
값을 모두 제공해야 합니다. DEBUG 빌드의 속성 inspector는 스타일 후보를
`Framework default`와 `Application`으로 표시하고, 이번 cascade로 새로 상속된 프레임워크
값도 표시합니다.

프레임워크 기본 스타일의 상태 트리거는 이제 애플리케이션 스타일의 base setter를 이깁니다. base setter로 기본 상태 값을 가리던 스타일(예: 비활성일 때도 투명해야 하는 `Background`)에는 기본 상태 값이 다시 나타납니다. 그 상태의 트리거를 선언하거나, 조건이 없는 트리거에 setter를 두어 모든 상태에서 값을 고정하거나, 모양 전체를 바꾸는 스타일이면 `OverridesDefaultStyle = true`를 지정합니다.

---

## 7. 전체 예제

```csharp
// 스타일 정의 (static, 공유, 테마 반응)
var flatButton = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Create(Control.BackgroundProperty,
            (Theme t) => t.Palette.ButtonHoverBackground.WithAlpha(0)),
        Setter.Create(Control.BorderBrushProperty, Color.Transparent),
        Setter.Create(Control.BorderThicknessProperty, 0.0),
    ],
    Triggers =
    [
        new StateTrigger
        {
            Match = VisualStateFlags.Hot,
            Setters = [Setter.Create(Control.BackgroundProperty,
                (Theme t) => t.Palette.ButtonHoverBackground)],
        },
    ],
};

var accentButton = new Style(typeof(Button))
{
    Setters =
    [
        Setter.Create(Control.BackgroundProperty, (Theme t) => t.Palette.Accent),
        Setter.Create(TextElement.ForegroundProperty, (Theme t) => t.Palette.AccentText),
        Setter.Create(Control.BorderBrushProperty, (Theme t) => t.Palette.Accent),
    ],
    Triggers =
    [
        new StateTrigger
        {
            Match = VisualStateFlags.Hot,
            Setters = [
                Setter.Create(Control.BackgroundProperty,
                    (Theme t) => t.Palette.Accent.Lerp(t.Palette.WindowBackground, 0.15)),
            ],
        },
        new StateTrigger
        {
            Match = VisualStateFlags.Pressed,
            Setters = [
                Setter.Create(Control.BackgroundProperty,
                    (Theme t) => t.Palette.Accent.Lerp(t.Palette.WindowBackground, 0.25)),
            ],
        },
    ],
};

// StyleSheet에 등록
window.StyleSheet = new StyleSheet();
window.StyleSheet.Define("accent", () => accentButton);

// StyleSheet 타입 규칙으로 적용 (컨테이너 범위)
var toolbar = new StackPanel().Horizontal().Spacing(4);
toolbar.StyleSheet = new StyleSheet();
toolbar.StyleSheet.Define<Button>(flatButton);
toolbar.Add(new Button().Content("Cut"));
toolbar.Add(new Button().Content("Copy"));

// StyleName으로 적용 (개별 요소)
var saveBtn = new Button { StyleName = "accent" };
saveBtn.Content("Save");
toolbar.Add(saveBtn);

// Local override — 모든 스타일 트리거 무시
var customBtn = new Button().Content("Custom");
customBtn.Background = Color.FromRgb(200, 60, 60);
toolbar.Add(customBtn);
```
