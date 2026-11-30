# Desktop app (Avalonia 12.2.0)

Cross-platform shell for v0.5.0 (PLAN §10). It references `src/Core` and never the WPF project.

```sh
dotnet run --project src/Desktop                                   # open the app
dotnet run --project src/Desktop -- --smoke-test                   # headless: render every page, print smoke-ok, exit 0
dotnet run --project src/Desktop -- --screenshots docs/images/desktop [--lang de]   # People/Outfits use the real demo game (temp folder)
dotnet test tests/Desktop.Tests                                    # Avalonia.Headless + rebalancer property tests
```

## Rules for pages

- Every page is a `PageViewModel` (title, helper line, optional primary action) plus a view registered in `ViewLocator`.
- Enter runs the page's primary action, and Esc goes back or closes the dialog (handled in `MainWindow`). Enter typed in a text box does not run a primary action that writes files (`PrimaryWritesFiles`); Ctrl+Enter always runs it. Keep one `primary` button per page.
- All text goes through `{l:Tr 'English text'}` (XAML) or `Loc.T` / `Loc.F` (C#). The catalogs are keyed by English text.
- Take every size and colour from tokens (`Themes/AppTheme.axaml`), never from literals. Font sizes are `DynamicResource FontSize*`, so the 100/125/150 % text setting (`FontScale`) reaches them.
- Set `AutomationProperties.Name` on every interactive control. `ShellTests` checks this for each page.

## Tokens

| Kind | Keys |
|---|---|
| Colours (same as WPF) | `AppBackgroundBrush` `SurfaceBrush` `RaisedBrush` `BorderBrush` `TextBrush` `MutedBrush` `AccentBrush` `AccentDarkBrush` `WarningBrush` `SuccessBrush` |
| New colours | `OnAccentBrush` `AccentBorderBrush` `DangerBrush` `InfoBrush` `OverlayBrush` |
| Spacing | `SpaceXs` 4 · `SpaceS` 8 · `SpaceM` 12 · `SpaceL` 16 · `SpaceXl` 24, plus `GapBelow*` thicknesses and `PagePadding` |
| Card | `CardRadius` 10 · `CardPadding` 18 · `ControlRadius` 6 · `InputRadius` 5 |
| Type ramp | text classes `page-title` 20 SemiBold · `section-header` 17 SemiBold · `body` 13 · `caption` 12 muted · `overline` 11 Bold accent. Nothing is smaller than 11. |
| Buttons | default · `primary` (accent fill) · `quiet` (row action) · `link` |
| Other classes | `RadioButton.sidebar` · `RadioButton.choice` · `Border.card` · `Border.raised` · `ToggleButton.lock` · `ListBox.virtual-list` · `ListBox.tree` |

## Shared pieces

| Piece | API |
|---|---|
| `Card` | `<c:Card Header="…">content</c:Card>` |
| `NoticeCard` | `Severity` (`Blocking` / `ShouldFix` / `Fyi`, shown as icon + "Must fix" / "Should fix" / "Good to know"), `Title`, `Messages` (strings), `Actions` (`NoticeAction(Label, Command)`), `Details` (behind "Show details"). It hides itself when empty. |
| `EmptyState` | `Title`, `Text`, `ActionText`, `Command` (one button) |
| `LoadingIcon` | Any size. `IsAnimated=false` for reduced motion. |
| `IAppDialog` | `await dialog.ShowAsync(DialogRequest.Confirm(title, message, ok, cancel))` returns the result string. Also `DialogRequest.Info`, or custom `DialogButton(Label, Result, IsPrimary, IsCancel)` and an optional `Severity`. |
| `ShareBar` | `Caption`, `Segments` (`ShareSegment(Label, Value, Brush, IsKeepNormal)`) |
| `ShareSliderList` | `DataContext = new ShareSliderListViewModel(groupNoun, [(label, value)…])`, plus `AddOutfit`, presets, `Undo`, `Message` (clamp reason) |
| `ShareRebalancer` | Pure: `SetValue`, `Add`, `Remove`, `ApplyPreset`, `Normalize`, `LargestRemainder`. Follows 05 §5.3. |
| `CategoryTree` | `DataContext = new CategoryTreeViewModel(roots)` of `CategoryNode(name, count, children)`. Tri-state; ←/→/Space. |
| `ISetupCandidatesProvider` | `FindAsync`, `ScanAsync`. The real one is `SessionSetupCandidatesProvider` (discovery, demo, chosen folder); `FakeSetupCandidatesProvider` stays for illustrative screenshots and tests. |
| `SessionHost` (`Session/`) | The app's one Core `GameSession` plus UI state: `State` (None / Loading / Ready / Failed), `Progress`, `ProgressText`, `ErrorText`, `HasChanges`; events `Opened`, `CategoriesChanged`. `OpenAsync`, `RescanAsync`, `CheckForChanges`, `RememberSetup`. Pages bind `Host.IsLoading` / `IsFailed` / `IsEmpty` / `IsReady` for their states (§10.10). |
| `NoticeItem` | A notice as data (`Severity`, `Title`, `Messages`, `Actions`, `Details`) for an `ItemsControl` whose template is a `NoticeCard`. |
| `BuildWorkspace` (`Rules/`) | The builds over Core's `BuildStore` (settings.json next to session.json): `Active`, `Builds`, `Edit(build, label, change)` and `Commit(draft, label)` record a global undo/redo history (`Undo`, `Redo`); `EnvironmentAsync` wraps `GameSession.BuildEnvironment()`; `Resolve`, `NeedsRepatch`, `Summary`. Event `Changed`. |
| `RuleEditorViewModel` (`Rules/`) | The wizard (PLAN §10.6) on a copy of the active build: steps Who? / Always gets / Sometimes gets / Check & save (`WizardStep` collapses to a summary + [Edit]), expert view, `CheckNowAsync` (CheckBuild + Plan in the background), fixes, overlap choices, ignore, `SaveAsync` (Plan → repatch question → Apply → Commit). With no rule it is the whole-build Check & save. |
| `OutfitPickerViewModel` + `OutfitPickerView` | Searchable outfit (or clothing-piece) list grouped by mod, with sex badge and safety chip; raises `Picked`. |
| `RepatchViewModel` | The hand-edited-file question (PLAN §10.9), shown by the shell's `RepatchLayer`; `Result` is the `HandEditChoice` or null. |
| `TextBox.mono` | Read-only monospace preview for diffs and written lines (`MonoFontFamily`). |
| Sub-tabs | `TabStrip` + `TabStripItem` (styled like `TabItem`) above a list, bound to `SelectedIndex`; labels carry counts ("Given out (3)"). |

## Virtual lists (50k rows)

- **Single-column lists:** `<ListBox Classes="virtual-list" ItemsSource="{Binding Rows}">`. ListBox already uses `VirtualizingStackPanel`, and the class fixes rows at 36 px.
  - Keep item templates flat (one Grid, no nested ItemsControls).
  - Never wrap the ListBox in a `ScrollViewer` or a `StackPanel`: unbounded height turns virtualization off. Give it a `*` row or a fixed `Height`.
- **Multi-column tables (People view):** use `TableView` (Avalonia 12 core, recycles rows and cells), which the theme already styles.
  - Do not use `Avalonia.Controls.DataGrid`: it is in maintenance mode.
  - Do not use `TreeDataGrid`: it needs a commercial or AGPL licence.
- **Trees:** flatten them like `CategoryTreeViewModel` (insert and remove only on expand), rather than using `TreeView`, which does not virtualize nested levels.
- **Search:** filter a projected list behind a 200–300 ms debounce, then replace `ItemsSource` once rather than editing the collection row by row.
