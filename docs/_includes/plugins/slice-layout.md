<!-- markdownlint-disable MD041 -->

| Identifier                                    | Title                              | Keybind            |
| --------------------------------------------- | ---------------------------------- | ------------------ |
| `whim.slice_layout.set_insertion_type.swap`   | Set slice insertion type to swap   | No default keybind |
| `whim.slice_layout.set_insertion_type.rotate` | Set slice insertion type to rotate | No default keybind |
| `whim.slice_layout.window.promote`            | Promote window in stack            | No default keybind |
| `whim.slice_layout.window.demote`             | Demote window in stack             | No default keybind |
| `whim.slice_layout.focus.promote`             | Promote focus in stack             | No default keybind |
| `whim.slice_layout.focus.demote`              | Demote focus in stack              | No default keybind |

The commands below only apply to the `heap_stack` layout, which manages its cells itself. They are
registered once per cell, so `N` runs from `0` to `2 * max_depth` - with the default `max_depth` of
2, that is `0` to `4`.

| Identifier                                      | Title                                    | Keybind            |
| ----------------------------------------------- | ---------------------------------------- | ------------------ |
| `whim.slice_layout.window.cycle`                | Cycle to the next window in the cell     | `LCtrl+W`          |
| `whim.slice_layout.window.cycle.reverse`        | Cycle to the previous window in the cell | `LCtrl+LShift+W`   |
| `whim.slice_layout.window.move_to_cell.N`       | Move window to cell N                    | No default keybind |
| `whim.slice_layout.window.swap_with_cell.N`     | Swap window with cell N                  | No default keybind |
| `whim.slice_layout.window.toggle_cell_outlines` | Toggle the cell outlines                 | No default keybind |

`window.toggle_cell_outlines` is not per-cell: it turns the cell outlines on and off for the whole
layout. See [heap stack](../configure/core/layout-engines.md#heap_stack).

In the `heap_stack` layout, `window.promote` and `window.demote` do the same thing as `window.cycle`
and `window.cycle.reverse`.

The `heap_stack` layout also reacts to the mouse rather than to commands. Dragging a window moves it
onto the cell under the cursor, <kbd>Ctrl</kbd> + dragging swaps the two cells' whole stacks, and
<kbd>Shift</kbd> + dragging the topmost window of the deepest cell halves that cell top and bottom so
the dragged window gets a cell of its own. Holding <kbd>Shift</kbd> outlines every cell of the
layout, with the deepest - the only one which splits - picked out, so you can tell which is which,
and `window.toggle_cell_outlines` keeps those outlines up between drags.
A split is capped at seven cells, and <kbd>Shift</kbd> + dragging onto any other cell behaves like a
plain drag. See
[heap stack](../configure/core/layout-engines.md#heap_stack) for the geometry and the preview
border.
