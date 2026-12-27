# Data Binding Guide

MewUI data binding is delegate based and free of reflection, so it stays compatible with Native AOT.

---

## 1. Core Concepts

### Binding without reflection

WPF and WinUI write **what to bind to** as a string and resolve it with reflection at run time. MewUI writes the same thing as **code**.

```xml
<!-- WPF -->
<TextBlock Text="{Binding UserName}" />
<TextBlock Text="{Binding Customer.City}" />
<TextBlock Text="{Binding Orders[0].Title}" />
<TextBlock Text="{Binding Total, StringFormat=N0}" />
```

```csharp
// MewUI
new TextBlock().Bind(TextBlock.TextProperty, vm, x => x.UserName);
new TextBlock().Bind(TextBlock.TextProperty, vm, x => x.Customer.City);
new TextBlock().Bind(TextBlock.TextProperty, vm, x => x.Orders[0].Title);
new TextBlock().Bind(TextBlock.TextProperty, vm, x => x.Total, total => $"{total:N0}");
```

A nested path is code as well, not a string. The compiler checks every step, a change notification is attached at every step, and replacing an intermediate object reconnects everything below it (section 4).

As the last line shows, WPF's `StringFormat` and `Converter` collapse into one thing here. Every value transformation is a `convert` delegate (section 3.3).

What follows from strings becoming code:

- **Native AOT compatible**: there is no reflection, so trimming is safe
- **Compile time checking**: a misspelled property or a type mismatch fails the build
- **IntelliSense and refactoring**: completion works, and renaming a property renames the binding

### Binding modes

```csharp
public enum BindingMode
{
    OneWay,   // source to control
    TwoWay,   // both directions
}
```

The target property decides the default. Input properties such as `TextBox.TextProperty` default to TwoWay, display properties such as `Label.TextProperty` default to OneWay. An explicit `mode` argument wins.

What happens when a binding resolves to TwoWay but has no way to write back depends on the API. A converted binding to an `ObservableValue` or to another element's property degrades to OneWay without `convertBack`. A read-only property of another element is bound OneWay when `mode` is omitted, and passing `BindingMode.TwoWay` for it throws. **An INotifyPropertyChanged source and a path binding throw.** Telling you immediately beats leaving an input control silently one-way.

### Precedence of a binding value

A value supplied by a binding wins over style values and inherited values, also when it equals the property's default value. Binding `BorderThickness` to 0, for example, gives 0 rather than the thickness of the style. `ClearBinding` returns the property to its style or inherited value. The full order is in [Value resolution order](Styling.md#value-resolution-order).

### Assigning to a bound property

Assigning to a property with a TwoWay binding writes to the source, exactly as user input does, and keeps the binding.

```csharp
var name = new ObservableValue<string>("Kim");
var nameBox = new TextBox().BindText(name);

nameBox.Text = "";   // name.Value is now "" as well
name.Value = "Lee";  // nameBox shows "Lee"
```

| To | Use | Source | Binding |
|---|---|---|---|
| Change the value | Property assignment, `SetValue` | Written when TwoWay | Kept when TwoWay, removed when OneWay |
| Change only what the control shows | `SetCurrentValue` | Not written | Kept |
| Remove the binding | `ClearBinding` | Not written | Removed |

A value set with `SetCurrentValue` stays until the source changes next.

- The source receives the value the property accepts. Assigning 150 to a slider whose `Maximum` is 100 writes 100, and raising `Maximum` afterwards leaves it at 100.
- The assigned value belongs to the binding, so `ClearBinding` takes it away as well. To keep a value, assign it after `ClearBinding`.
- An exception thrown by a change handler of the control, such as `ValueChanged`, reaches the code that assigned. An exception thrown while the source is being written does not.

When you reuse one element for different data, bind it to the new source or call `ClearBinding` before you assign. An assignment made while the previous binding is still in place changes the previous data. The `Bind` and `Unbind` callbacks of an item template, and `PrepareContainer` and `ClearContainer`, are the exception: a value assigned there to the item container or to an element in it is not written to the previous item and takes the place of the binding. A selection that a control changes by itself there, as a `ComboBox` does when it is given another `ItemsSource`, is not written to an item either: the control shows the selection its binding supplies, whichever of the two you set first.

---

## 2. Source Kinds

A binding source is one of three things. All of them use the same API from section 3.

### 2.1 ObservableValue\<T>

A container that holds one value and announces changes, so you write no notification code.

```csharp
var name = new ObservableValue<string>("default");

string current = name.Value;
name.Value = "new value";

name.Changed += () => Console.WriteLine("changed");
```

A `coerce` delegate constrains the value.

```csharp
var percent = new ObservableValue<double>(50, v => Math.Clamp(v, 0, 100));
percent.Value = 150;  // 100
percent.Value = -10;  // 0
```

### 2.2 INotifyPropertyChanged view models

A view model with ordinary properties works as a source once it implements `INotifyPropertyChanged`. The subscription is weak, so a long-lived view model does not keep the view alive.

```csharp
sealed class UserViewModel : INotifyPropertyChanged
{
    private string _name = "";

    public event PropertyChangedEventHandler? PropertyChanged;

    public string Name
    {
        get => _name;
        set
        {
            _name = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Name)));
        }
    }
}
```

A notification whose property name is null or empty means "everything changed" and re-reads the value.

### 2.3 A MewProperty on another MewObject

Connects one control's property straight to another's.

```csharp
new ProgressBar().Bind(RangeBase.ValueProperty, slider, RangeBase.ValueProperty);
```

The binding is two-way when the target is an input control. The source control supplies the first value, and from then on input on either side shows up on the other. Pass `mode` to only follow the source.

```csharp
// The slider and the number box share one value
new NumericUpDown().Bind(RangeBase.ValueProperty, slider, RangeBase.ValueProperty);

// Only follows the slider
new NumericUpDown().Bind(RangeBase.ValueProperty, slider, RangeBase.ValueProperty, BindingMode.OneWay);
```

A value entered in or assigned to the target is written as if it had been entered in the source control.

- When the source adjusts the value to its own range, the target shows the adjusted value.
- When the property of the source is bound two-way to a view model, the value reaches the view model and that binding stays in place.

State that a control or a window decides for itself is a read-only property. It cannot be a target, but it works as a source.

```csharp
// Enabled while the editor has something to undo
undoButton.Bind(UIElement.IsEnabledProperty, editor, TextBase.CanUndoProperty);

// Follows the size of the window
sizeText.Bind(TextBlock.TextProperty, window, Window.ClientSizeProperty, size => $"{size.Width:0} x {size.Height:0}");
```

To make a property of a control follow another property of the same control, use [`Setter.Bind`](Styling.md#28-setters-that-follow-another-property) in a style.

### 2.4 Choosing between them

`ObservableValue<T>` writes the notification code for you, which suits a **view model that only serves MewUI**. `INotifyPropertyChanged` suits **an existing MVVM view model or one shared with another framework**. You can mix both in one view model, and mix them within a single path (section 4).

A plain property with no notification cannot be a source. It is read once and then stops updating.

---

## 3. Attaching a Binding

### 3.1 Fluent shorthands

Frequently bound properties have a dedicated method that takes an `ObservableValue<T>`.

```csharp
new TextBox().BindText(name)                        // two-way
new Label().BindText(name)                          // one-way
new Label().BindText(count, c => $"count: {c}")     // converted
new CheckBox().BindIsChecked(isChecked)
new Slider().BindValue(volume)
new Button().BindIsVisible(isVisible).BindIsEnabled(isEnabled)
```

### 3.2 Bind and SetBinding

The general API works with any `MewProperty<T>`. `Bind` returns the element for chaining; `SetBinding` is the lower level method offering the same overloads.

```csharp
// ObservableValue
element.Bind(Control.BackgroundProperty, colorSource);

// INotifyPropertyChanged view model
new Label().Bind(Label.TextProperty, vm, x => x.Name);

// A TwoWay target is two-way as written; the write path comes from the getter expression
new TextBox().Bind(TextBox.TextProperty, vm, x => x.Name);

// Pass a setter only to decide how the write happens
new TextBox().Bind(TextBox.TextProperty, vm,
    x => x.Name,
    (owner, value) => owner.Name = value.Trim());

// An ObservableValue reached through an owner. This overload does not require INotifyPropertyChanged.
new Label().Bind(Label.TextProperty, settings, x => x.Caption);

// Another element's property
element.Bind(TextBlock.TextProperty, otherElement, Window.TitleProperty);
```

`setter` is optional. Without one, the write path is built from the getter expression at compile time. Pass one to normalize or validate on the way in, and it takes precedence.

A build where the generator does not run (see the SDK requirement in 4.1) has no such synthesis. There, binding a TwoWay target without a `setter` **throws**. Pass a `setter` or state `mode: BindingMode.OneWay`.

A getter over an `INotifyPropertyChanged` source must read **exactly one member**, because the observed property name comes from that expression. No parameter is offered for passing the name directly, so the name and the value it reads cannot drift apart. To walk more than one member, see section 4.

### 3.3 Conversion

When the source type and the target type differ, pass `convert`. TwoWay also needs `convertBack`.

```csharp
// A number as display text
new Label().Bind(Label.TextProperty, vm,
    x => x.Temperature,
    value => $"{value:0.0} C");

// Inverted boolean: hide the results while loading
results.Bind(UIElement.IsVisibleProperty, vm,
    x => x.IsLoading,
    loading => !loading);

// Presence of a value as visibility
banner.Bind(UIElement.IsVisibleProperty, vm,
    x => x.ErrorMessage,
    message => !string.IsNullOrEmpty(message));

// Two-way needs convertBack
textBox.Bind(TextBase.TextProperty, intSource,
    convert: i => i.ToString(),
    convertBack: s => int.TryParse(s, out var v) ? v : 0);
```

With an `ObservableValue` source and a visibility or enabled target, the `BindIsVisible(source, convert)` and `BindIsEnabled(source, convert)` shorthands do the same job.

Where WPF has you write a `BooleanToVisibilityConverter` or its inverted twin, here it is one lambda. There is no converter class to define and no resource to register.

Keep every computation in `convert`. Computation inside the getter leaves nothing to decide what should be observed.

### 3.4 Putting it together

```csharp
class LoginViewModel
{
    public ObservableValue<string> Username { get; } = new("");
    public ObservableValue<bool> RememberMe { get; } = new(false);
    public ObservableValue<string> ErrorMessage { get; } = new("");
    public ObservableValue<bool> IsLoading { get; } = new(false);

    public void Login()
    {
        if (string.IsNullOrEmpty(Username.Value))
        {
            ErrorMessage.Value = "Enter a user name";
            return;
        }

        IsLoading.Value = true;
    }
}
```

```csharp
new StackPanel()
    .Vertical()
    .Spacing(8)
    .Children(
        new TextBox()
            .Placeholder("User name")
            .BindText(vm.Username),

        new CheckBox()
            .Content("Stay signed in")
            .BindIsChecked(vm.RememberMe),

        new Label()
            .Foreground(Color.FromRgb(200, 60, 60))
            .BindText(vm.ErrorMessage),

        new Button()
            .Content("Sign in")
            .OnCanClick(() => !vm.IsLoading.Value)
            .OnClick(() => vm.Login()))
```

---

## 4. Nested Paths

When the source sits one level in, use a path. A path is a **chain of segments**, and each segment subscribes to its own owner. Replacing an intermediate object reconnects everything downstream.

A path does not care which source kind it walks. `ObservableValue`, `MewProperty` and `INotifyPropertyChanged` members can appear in the same chain.

### 4.1 One dotted line

This is the recommended form. Dotted member access is split into a segment chain at compile time.

```csharp
new Label().Bind(Label.TextProperty, vm, x => x.CurrentUser.Profile.DisplayName);
```

Each step picks how to observe from the member's type: `PropertyChanged` for `INotifyPropertyChanged`, the wrapper's notification for `ObservableValue<T>`, the matching `{Name}Property` for a `MewObject`, and a non-observing segment when none of those apply.

Six syntax forms are accepted.

| Form | Example |
|------|---------|
| Member access | `x.A.B` |
| Null-conditional | `x.A?.B` |
| Cast | `((User)x.Current).Name` |
| `as` cast | `(x.Current as User).Name` |
| Null-forgiving | `x.A!.B` |
| Constant indexer | `x.Items[0].Name` |

Computed expressions, method calls and conditional operators are not paths and produce a compile error. Move computation into `convert`. Indexer arguments must be constants, because the generated path is a static field and cannot hold a local from the call site.

This form requires **.NET 9 SDK or newer** to build. Below Roslyn 4.12 the source generator cannot load, multi-step access becomes a compile error, and you use the explicit chain in 4.2 instead. Only the syntax is lost, not the capability. The target framework you build for does not matter, only the SDK you build with.

### 4.2 Explicit chain

Use this to keep a path in a static field shared by several elements, or to support builds where the generator does not run. A `BindingPath` is immutable and holds no root instance until it is attached.

```csharp
static readonly BindingPath<AppViewModel, string> DisplayNamePath = BindingPath
    .From<AppViewModel>()
    .ThenNotifying(x => x.CurrentUser!)
    .ThenNotifying(x => x.DisplayName);

new Label().Bind(Label.TextProperty, vm, DisplayNamePath, fallbackValue: "-");
```

Add `!` to a nullable intermediate so the next segment's owner type is non-nullable. The operator does not disable the runtime null checks.

### 4.3 Segment kinds

| How it is appended | Owner | Observes changes | TwoWay leaf |
|--------------------|-------|------------------|-------------|
| `Then(getter)` | anything | No | No |
| `Then(selector)` | an owner exposing `ObservableValue<T>` | Yes | Yes |
| `Then(property)` | `MewObject` | Yes | Unless the property is read-only |
| `ThenNotifying(getter, setter?)` | `INotifyPropertyChanged` | Yes | When a setter is supplied |
| `ThenIndexed(getter)` | a notifying collection or indexer | Yes | No |

A non-observing `Then(getter)` is evaluated on the initial attach and whenever an upstream segment rebuilds the chain below it. A change in the getter result alone raises nothing, so the binding does not refresh. That is the right choice when the intermediate value never changes after construction.

### 4.4 Null and fallback

- A null intermediate makes the path unavailable and applies `fallbackValue`. The getter overloads of 3.2 take one as well, right after the getter or `convert`.
- Without a `fallbackValue`, the default value of the property type (`default(T)`) is used. It is a binding value as well, so it wins over the style value. To keep the look of the style until the path connects, pass that value as `fallbackValue`.
- When an observed intermediate becomes non-null again, the path reconnects automatically.
- **Null from the last segment is the real source value** and is not replaced by the fallback.
- A selector that returns a null `ObservableValue` is a broken path and throws.

The observer never calls a downstream selector with a null owner. C# cannot express that runtime guarantee in the generic signature, so nullable intermediate parameters use `!` as in the example above.

### 4.5 TwoWay paths

The last segment must be writable; see the last column in 4.3. A converted TwoWay path needs `convertBack`, and **a path binding throws rather than degrading to OneWay in silence.**

While a path is unavailable, target changes are not buffered. When it reconnects, the current source value overwrites the fallback or any temporary value.

### 4.6 Collections

`ObservableCollection<T>` also implements `INotifyPropertyChanged`, so a collection's own properties are observed.

```csharp
new Label().Bind(Label.TextProperty, vm, x => x.Items.Count, count => $"{count} items");
```

Indexers are observed too. When the owner implements `INotifyCollectionChanged` the segment subscribes to collection changes; when it only implements `INotifyPropertyChanged` it subscribes to the conventional `Item[]` indexer notification.

```csharp
// Updates when the element at index 0 is replaced or an item is inserted before it
new Label().Bind(Label.TextProperty, vm, x => x.Items[0].Name);

// Explicit chain
BindingPath.From<AppViewModel>()
    .ThenNotifying(x => x.Items)
    .ThenIndexed(x => x[0]);
```

In the dotted form the **declared static type** decides. A property declared as `IReadOnlyList<T>` does not become an observing segment even when the instance is an `ObservableCollection<T>`. Calling `ThenIndexed` directly checks the instance instead, so it has no such limit.

An index that no longer exists makes the path unavailable and applies `fallbackValue`. When the indexer is the last segment, rule 4.4 applies and null is delivered as the real value.

**For list UI itself, use `ItemsSource`.** List controls observe additions and removals on their own. An indexer in a path is for watching one item at a fixed position.

### 4.7 Diagnostics

| ID | Severity | Meaning |
|----|----------|---------|
| MEW1201 | Warning | A non-observing `Then` whose owner implements `INotifyPropertyChanged`. Offers a fix to `ThenNotifying` |
| MEW1202 | Error | A `ThenNotifying` getter that is not a single member access |
| MEW1203 | Error | A dotted multi-step getter in a build where the generator does not run |
| MEWG001 | Error | A getter that cannot be split into path segments |

---

## 5. Combining Several Sources

A displayed value that depends on more than one source cannot be expressed as a path, because a path is a chain with one subscription per step. `Bind` therefore also takes two to four inputs and a combine function, and recomputes the value whenever any input changes.

When every input is a notifying property of the same view model, pass the getters after the source and the combine function last.

```csharp
new TextBlock().Bind(TextBlock.TextProperty, vm,
    x => x.FirstName,
    x => x.LastName,
    (first, last) => $"{first} {last}");
```

When the inputs come from different objects or from different kinds of source, wrap each one in `BindingInput.From`.

```csharp
new TextBlock().Bind(TextBlock.TextProperty,
    BindingInput.From(order, x => x.Customer.Name),
    BindingInput.From(quantitySlider, RangeBase.ValueProperty),
    BindingInput.From(unitPrice),
    (customer, count, price) => $"{customer}: {count * price:0.00}");
```

| Input | Source |
|-------|--------|
| `BindingInput.From(vm, x => x.Name)` | An INotifyPropertyChanged property (2.2). A dotted getter follows 4.1 |
| `BindingInput.From(root, path)` | A `BindingPath` (4.2) |
| `BindingInput.From(observable)` | An `ObservableValue<T>` (2.1) |
| `BindingInput.From(element, RangeBase.ValueProperty)` | Another element's property (2.3) |

- The binding is always one-way, also on a target that is two-way by default such as `TextBox.Text`. What the user types stays on the target until an input changes.
- The combine function runs only while every input is available. While a null intermediate breaks an input's path, the target shows the property type's default value, or `fallbackValue` when you pass one right before the combine function. A `null` that an input actually holds reaches the combine function as a value.
- When an input cannot be read or the combine function throws, the target keeps its last value and the binding reports the error. The next change tries again.
- An input from `BindingInput.From` can be used in several bindings. Each binding observes the source on its own, and `ClearBinding`, disposing the target, and `TemplateContext.Reset` release it like any other binding.

```csharp
new TextBlock().Bind(TextBlock.TextProperty, vm,
    x => x.Customer.Name,
    x => x.Total,
    "-",                                   // fallbackValue
    (name, total) => $"{name}: {total}");
```

When the view model can own the combined value, letting it compute and notify (a `FullName` property, for example) is still simpler, because the view then watches one thing.

A computation over a single source does not need any of this. Use `convert` from 3.3.

---

## 6. Lifetime and Memory

Every observing segment uses a weak subscription, so a long-lived source never keeps a target alive. The reverse does not hold: a target owns its active bindings and therefore keeps the root and the current path objects alive until `ClearBinding`, target disposal, or `TemplateContext.Reset`.

Bindings are released automatically when the control is disposed.

```csharp
var textBox = new TextBox().BindText(vm.Name);  // released when the window closes
```

`ClearBinding` removes the binding **and the value it supplied**, revealing the next lower value source. Note that no value is left behind.

Subscriptions you make directly on an `ObservableValue` are yours to release.

```csharp
counter.Subscribe(OnChanged);
counter.Unsubscribe(OnChanged);
```

`static` on the lambdas you pass to a path is recommended, not required. A path stores its delegates, so a captured object lives as long as the path or any binding using it.

---

## 7. Methods by Control

### Label

| Method | Direction | Description |
|--------|-----------|-------------|
| `BindText(ObservableValue<string>)` | One-way | Text |
| `BindText<T>(ObservableValue<T>, Func<T, string>)` | One-way | Converted |

### TextBox / MultiLineTextBox

| Method | Direction | Description |
|--------|-----------|-------------|
| `BindText(ObservableValue<string>)` | Two-way | Text input |

### Button

| Method | Direction | Description |
|--------|-----------|-------------|
| `BindContent(ObservableValue<string>)` | One-way | Button text |
| `BindContent<T>(ObservableValue<T>, Func<T, string>)` | One-way | Converted |

### CheckBox / RadioButton / ToggleSwitch

| Method | Direction | Description |
|--------|-----------|-------------|
| `BindIsChecked(ObservableValue<bool>)` | Two-way | Checked state |

### ListBox / ComboBox

| Method | Direction | Description |
|--------|-----------|-------------|
| `BindSelectedIndex(ObservableValue<int>)` | Two-way | Selected index |

When `SelectedIndex` and `SelectedItem` are bound to different sources, the two sources are kept at the same selection. Changing one source writes the new selection to the other. If the sources differ when you bind them, the selection of the one bound last stays.

When a source does not accept a selection and keeps another value, for example through `coerce`, the control selects that value as well. `GridView`, `TreeView`, `TabControl` and `NavigationView` do the same.

### Calendar / DatePicker

| Method | Direction | Description |
|--------|-----------|-------------|
| `BindSelectedDate(ObservableValue<DateTime?>)` | Two-way | Selected date |
| `BindSelectedDate<TSource>(ObservableValue<TSource>, convert, convertBack?)` | Two-way with convertBack | Converted |

### Slider / ProgressBar

| Method | Direction | Description |
|--------|-----------|-------------|
| `BindValue(ObservableValue<double>)` | Two-way on Slider, one-way on ProgressBar | Value |

### UIElement (common)

| Method | Direction | Description |
|--------|-----------|-------------|
| `BindIsVisible(ObservableValue<bool>)` | One-way | Visibility |
| `BindIsEnabled(ObservableValue<bool>)` | One-way | Enabled state |

### Any MewProperty

| Method | Direction | Description |
|--------|-----------|-------------|
| `Bind(MewProperty<T>, ObservableValue<T>)` | Default | Direct |
| `Bind(MewProperty<TProp>, ObservableValue<TSource>, convert, convertBack?)` | Default | Converted |
| `Bind(MewProperty<T>, TSource, getter, setter?)` | Target default | INotifyPropertyChanged source (2.2); setter optional |
| `Bind(MewProperty<TProp>, TSource, getter, convert, setter?, convertBack?)` | Two-way with convertBack | Converted INotifyPropertyChanged source |
| `Bind(MewProperty<T>, TSource, Func<TSource, ObservableValue<T>>)` | Default | `ObservableValue` reached through an owner |
| `Bind(MewProperty<T>, MewObject, MewProperty<T>, mode?)` | Target default | Another element's property (2.3) |
| `Bind(MewProperty<TProp>, MewObject, MewProperty<TSource>, convert, convertBack?, mode?)` | Target default with convertBack | Another element's property, converted |
| `Bind(MewProperty<T>, TRoot, BindingPath<TRoot, T>, mode?, fallbackValue?)` | Default | Path (section 4) |
| `Bind(MewProperty<T>, TSource, getter, fallbackValue, setter?)` | Target default | INotifyPropertyChanged source with a fallback (4.4) |
| `Bind(MewProperty<TProp>, TSource, getter, convert, fallbackValue, setter?, convertBack?)` | Two-way with convertBack | Converted, with a fallback (4.4) |
| `Bind(MewProperty<TProp>, TSource, getter1, getter2, fallbackValue?, combine)` | One-way | Two to four properties of one source (section 5) |
| `Bind(MewProperty<TProp>, BindingInput<T1>, BindingInput<T2>, fallbackValue?, combine)` | One-way | Two to four inputs (section 5) |

`SetBinding` offers the same set; `Bind` is the fluent wrapper over it.

---

## 8. Best Practices

### Use a source that raises notifications

```csharp
// Good: ObservableValue
class ViewModel { public ObservableValue<string> Name { get; } = new(""); }

// Good: INotifyPropertyChanged
class ViewModel : INotifyPropertyChanged { public string Name { get; set; } }

// Bad: nothing notifies, so the binding never updates
class ViewModel { public string Name { get; set; } }
```

### Keep display logic in the UI layer

```csharp
// Good: convert at the binding
new Label().BindText(vm.Price, p => $"${p:N0}");

// Bad: formatting in the view model
class ViewModel { public ObservableValue<string> FormattedPrice { get; } }
```

### Validate with coerce

```csharp
var age = new ObservableValue<int>(0, v => Math.Clamp(v, 0, 150));
```

### Dotted paths for one use, explicit chains for sharing

```csharp
// Used in one place
label.Bind(Label.TextProperty, vm, x => x.CurrentUser.Profile.DisplayName);

// Shared by several elements
static readonly BindingPath<AppViewModel, string> DisplayName = /* section 4.2 */;
```
