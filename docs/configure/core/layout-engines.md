# Layout Engines

A "layout engine" or <xref:Whim.ILayoutEngine> in Whim is responsible for arranging windows in a workspace. Each workspace has a single active layout engine, and can cycle through different layout engines.

## Available layout engines

| Engine                  | TL;DR                                                                    |
| ----------------------- | ------------------------------------------------------------------------ |
| [`focus`](#focus)       | One window at a time                                                     |
| [`slice`](#slice)       | `Awesome`/`dwm`-style dynamic tiling (primary/stack, multi-column, etc.) |
| [`tree`](#tree)         | `i3`-style dynamic tiling (arbitrary grids)                              |
| [`floating`](#floating) | All windows are free-floating                                            |

## Example Usage

```yaml
layout_engines:
  entries:
    - type: tree
      initial_direction: right

    - type: slice
      variant:
        type: row

    - type: slice
      variant:
        type: column

    - type: slice
      variant:
        type: primary_stack

    - type: slice
      variant:
        type: secondary_primary_stack

    - type: slice
      variant:
        type: multi_column_stack
        columns: [2, 1, 0]

    - type: slice
      variant:
        type: secondary_primary_stack
        primary_capacity: 1
        secondary_capacity: 2

    - type: heap_stack
      max_depth: 2

    - type: focus
      maximize: false
```

## `focus`

The `focus` layout engine displays one window at a time.

```yaml
layout_engines:
  entries:
    - type: focus
      maximize: false
```

To show the window in the specified direction, call the `whim.core.focus_window_in_direction.(left|right|up|down)` command - see the [Commands](commands.md) page for more information.

To reorder windows, calling `whim.core.swap_window_in_direction.(left|right|up|down)` will swap the current window with the window in the specified direction. **This will not change the focused window.**

Windows which are not focused are minimized to the taskbar.

![Focus demo](../../images/layout-engines/focus.gif)

## `slice`

The `slice` layout engine, inspired by `Awesome` and `dwm`, arranges windows in a configurable grid according to deterministic algorithm.

The YAML/JSON configuration supports built-in layouts, such as primary/stack, multi-column, and secondary primary stack. Arbitrary layouts can be created by nesting areas in the C# configuration - see [Defining different `SliceLayouts`](../../script/core/layout-engines.md#defining-different-slicelayouts)

Commands for the `slice` layout engine can be found on the [Slice Layout](../plugins/slice-layout.md#commands) plugin page.

### Layout Variants

### Column Layout

- **Description**: Creates a column layout, where windows are stacked vertically.
- **Example**:

  ```yaml
  layout_engines:
    entries:
      - type: slice
        variant: column
  ```

![Column layout demo](../../images/layout-engines/column.gif)

#### Row Layout

- **Description**: Creates a row layout, where windows are stacked horizontally.
- **Example**:

  ```yaml
  layout_engines:
    entries:
      - type: slice
        variant: row
  ```

![Row layout demo](../../images/layout-engines/row.gif)

#### Primary Stack Layout

- **Description**: Creates a primary stack layout, where the first window takes up half the screen, and the remaining windows are stacked vertically on the other half.
- **Example**:

  ```yaml
  layout_engines:
    entries:
      - type: slice
        variant: primary_stack
  ```

![Primary stack layout demo](../../images/layout-engines/primary-stack.gif)

#### Multi-Column Stack Layout

- **Description**: Creates a multi-column layout with the given number of windows in each column. `[2, 1, 0]` will create a layout with 3 columns, where the first column has 2 windows, the second column has 1 window, and the third column has infinite windows.
- **Properties**:
  - `columns`: An array of integers specifying the number of windows in each column.
- **Example**:

  ```yaml
  layout_engines:
    entries:
      - type: slice
        variant: multi_column_stack
        columns: [2, 1, 0]
  ```

![Multi-column stack layout demo](../../images/layout-engines/multi-column-stack.gif)

#### Secondary Primary Stack Layout

- **Description**: Creates a three-column layout, where the primary column is in the middle, the secondary column is on the left, and the overflow column is on the right. The middle column takes up 50% of the screen, and the left and right columns take up 25%.
- **Properties**:
  - `primary_capacity`: The number of rows in the primary column. This must be a non-negative integer. Default is 1.
  - `secondary_capacity`: The number of rows in the secondary column. This must be a non-negative integer. Default is 2.
- **Example**:

  ```yaml
  layout_engines:
    entries:
      - type: slice
        variant: secondary_primary_stack
        primary_capacity: 1
        secondary_capacity: 2
  ```

![Secondary primary stack demo](../../images/layout-engines/secondary-primary-stack.gif)

## `heap_stack`

The `heap_stack` layout engine divides the screen into a tree of cells along the right hand edge, where each cell can hold a stack of windows.

Each region splits into a cell taking the left three fifths, and a right two fifths column which is split top and bottom between the next cell and the level below it. Empty cells are pruned and their space goes back to their siblings, so one window fills the whole screen, two windows give a 3:2 split, three windows put the right column top and bottom, and each window after that splits the bottom right cell again.

```yaml
layout_engines:
  entries:
    - type: heap_stack
      max_depth: 2
```

| Property    | Description                                                                                                                                                     |
| ----------- | --------------------------------------------------------------------------------------------------------------------------------------------------------------- |
| `max_depth` | How many times the right hand column is subdivided, giving `2 * max_depth + 1` cells. Must be an integer between 1 and 6. Default is 2, which gives five cells. |

Each level takes the left three fifths and the top of the right two fifths - 80% of the area - and
passes the remaining 20% down, so every extra level shrinks the new cells to 0.4 of the width and
0.5 of the height of the level above:

| `max_depth`       | Cells | Deepest cell at 1920x1080 | Deepest cell at 3840x2160 |
| ----------------- | ----- | ------------------------- | ------------------------- |
| `1`               | 3     | 768 x 540                 | 1536 x 1080               |
| **`2`** (default) | **5** | **307 x 270**             | **614 x 540**             |
| `3`               | 7     | 123 x 135                 | 246 x 270                 |
| `4`               | 9     | 49 x 68                   | 98 x 135                  |
| `5`               | 11    | 20 x 34                   | 39 x 68                   |
| `6`               | 13    | 8 x 17                    | 16 x 34                   |

A Windows title bar is roughly 30 to 40 pixels tall, so `max_depth: 3` is already cramped at 1080p
and `max_depth: 5` and beyond are unusable at any resolution. Note that a 4K screen is often at 150%
scaling, which makes its usable size closer to the 2560x1440 column. Stay at the default unless you
have a large monitor at a low scaling.

Two things worth knowing before you raise it:

- **`max_depth` and splitting are mutually exclusive past 2.** Holding <kbd>Shift</kbd> while
  dragging splits the deepest cell in half, but only while the layout has fewer than seven cells.
  `max_depth: 3` starts with exactly seven, and `max_depth: 4` starts with nine, so at both of those
  the split does nothing at all - see [Splitting the deepest cell](#splitting-the-deepest-cell).
- **Raising `max_depth` gives you cells you will not fill.** Windows fill the cells in order, so the
  new cells only get used once you have more windows than the shallower cells can hold.

Once every cell is occupied, further windows stack on the first cell rather than the last one, which is the largest and so stays readable.

### Stacking

The windows in a cell all sit at the cell's rectangle and cover one another, like a stack of
papers covering the sheet below it. Only the topmost one is visible, but the others stay open -
they are not minimized, so surfacing one costs nothing. Whichever window of a cell is focused is
the one on top, so focus follows the stack.

Minimizing a window takes it out of its cell and remembers which cell it came from. Restoring it
puts it back on top of that cell, so it is visible again instead of being buried under the
windows which used to be above it.

### Working with cells

Because this layout manages its cells itself, it brings a few extra commands - see the [Slice layout plugin](../../_includes/plugins/slice-layout.md) page for the full list.

| Command                                         | What it does                                                 | Keybind                                       |
| ----------------------------------------------- | ------------------------------------------------------------ | --------------------------------------------- |
| `whim.slice_layout.window.cycle`                | Cycle to the next window stacked in the focused cell         | <kbd>Ctrl</kbd>+<kbd>W</kbd>                  |
| `whim.slice_layout.window.cycle.reverse`        | Cycle to the previous one                                    | <kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>W</kbd> |
| `whim.slice_layout.window.move_to_cell.N`       | Move the focused window to the top of cell N                 | None                                          |
| `whim.slice_layout.window.swap_with_cell.N`     | Swap the focused window's cell with cell N, contents and all | None                                          |
| `whim.slice_layout.window.toggle_cell_outlines` | Turn the cell outlines on and off                            | None                                          |

`window.toggle_cell_outlines` draws every cell of the layout as a thin border, picks out the
deepest one - the only cell that [splitting](#splitting-the-deepest-cell) will act on - in a
brighter, thicker border, and marks the cell holding the focused window in white. It is the same
overlay that appears while you hold <kbd>Shift</kbd> mid-drag, kept up between drags. It is off
until you ask for it, and the command toggles it either way.

`whim.slice_layout.window.promote` and `whim.slice_layout.window.demote` behave like `cycle` and `cycle.reverse` in this layout.

### Seeing the cells

Hold <kbd>Shift</kbd> - with or without dragging - and the layout describes itself, in the style of
PowerToys FancyZones. Every cell on screen is filled with a translucent block labelled with its
cell number in the corner and its size across the middle, and the deepest cell - the only one
[splitting](#splitting-the-deepest-cell) acts on - is picked out in a different colour and marked
as splittable. The fill is deliberately faint, so the windows underneath stay readable: the point
is to read the layout, not to cover it.

Letting go of <kbd>Shift</kbd> takes the blocks away again. `window.toggle_cell_outlines` is a
separate, quieter thing: thin borders instead of filled blocks, kept up between gestures, off
until you ask for it.

### Splitting the deepest cell

Stacking shares a cell between windows; sometimes a window deserves a cell to its own. Hold
<kbd>Shift</kbd> while dragging the topmost window of the **deepest** cell - the last one on screen -
and that cell is cut in half top and bottom, with the dragged window taking the lower half and the
rest of the stack staying in the upper one.

While <kbd>Shift</kbd> is held, the layout outlines itself: every cell on screen is drawn with a
thin border, and the deepest one - the only cell which splits - is drawn in a brighter colour with a
thicker border. If the drop would split, the cell it would create is outlined on top of that. So
you can see both where you are in the layout and where the new cell will land, before you let go.
Releasing the mouse applies the split; letting go over nothing cancels it.

| Gesture                 | What it does                                               |
| ----------------------- | ---------------------------------------------------------- |
| Drag                    | Move the window onto the target cell's stack               |
| <kbd>Ctrl</kbd> + drag  | Swap the two cells' whole stacks                           |
| <kbd>Shift</kbd> + drag | Split the deepest cell, and give the window the lower half |

Only the deepest cell splits, so a split always extends the spine rather than cutting a hole in the
middle of the layout. The cut is always top and bottom - the same way the right two fifths of every
level is already divided - so the new cell reads as one more step down the same 3:2 chain. It is
ordered directly after the cell it was cut from, and the cells above are left exactly where they
were. Unlike the other two gestures, a split does not pack the cells forward, since the point of it
is that the new cell sits where the tree says it does.

One thing has to be true for a <kbd>Shift</kbd> drag to split, and otherwise it behaves like a plain
drag:

- **The window has to come from the deepest cell.** <kbd>Shift</kbd> + drag anywhere else just stacks
  the window, the same as dropping it without a modifier.

The deepest cell does not need a second window. Splitting a cell which holds only the dragged window
does cost you a cell without visibly changing the layout, because the half it leaves behind is empty
and pruning collapses an empty cell straight into the new one - so the new cell simply swallows the
old cell's space back. The outline shows you this: the highlighted cell is drawn at exactly the size
the new one will be, so you can see that the split will cost a cell before you commit to it. Stack
two windows in the deepest cell first if you want the split to actually make room.

A layout has at most **seven cells**, so there are only two splits' worth beyond the five that
`max_depth: 2` starts with. Once there are that many, <kbd>Shift</kbd> + drag falls back to an
ordinary stacked drag - though the outlines still appear, so you can still see the cells. The limit
counts every cell rather than only the ones on screen, so an empty cell still uses one of the seven -
but pruning collapses it, which is why the screen usually shows fewer. When a cell's window moves
away again, its half collapses back into its sibling and the layout packs itself up.

The per-cell commands are left unbound: which keys they should take is a matter of taste, and how
many cells there are depends on `max_depth`. Binding any of them to a bare letter or digit would
stop you from typing it into an application, so give each one at least one modifier. See
[keybinds](./keybinds.md) for the syntax:

```yaml
keybinds:
  entries:
    - command: whim.slice_layout.window.swap_with_cell.0
      keybind: LCtrl+LShift+LAlt+1
```

Dragging a window onto another cell moves it onto the top of that cell's stack, and the cells
afterwards slide forward to fill the gap left behind. Holding <kbd>Ctrl</kbd> while dropping
instead swaps the two cells' whole stacks.

## `tree`

The `tree` layout engine is a layout that allows users to create arbitrary grid layouts, similar to `i3`. Unlike the [`slice`](#slice) layout engine, windows can can be added in any location at runtime.

The `tree` supports an `initial_direction` property, which specifies the direction of the first split. The available directions are `left`, `right`, `up`, and `down`.

```yaml
layout_engines:
  entries:
    - type: tree
      initial_direction: right
```

![Tree demo](../../images/layout-engines/tree.gif)

Commands for the `tree` layout engine can be found on the [Tree Layout](../plugins/tree-layout.md#commands) plugin page.

## `floating`

The `floating` layout engine is a layout that has all windows being free-floating. To have specific windows float within a different layout, see the [Floating Window Plugin](../plugins/floating-window.md).

```yaml
layout_engines:
  entries:
    - type: floating
```

![Floating layout demo](../../images/layout-engines/floating.gif)
