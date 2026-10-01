# Floating Window Plugin

The `FloatingWindowPlugin` adds the ability to float windows in Whim across workspaces.

![Floating window demo](../../images/floating-window-demo.gif)

```yaml
plugins:
  floating_window:
    is_enabled: true
```

## Configuration

| Property     | Description                                        |
| ------------ | -------------------------------------------------- |
| `is_enabled` | Whether the plugin is enabled. Defaults to `true`. |

[!INCLUDE [Commands](../../_includes/plugins/floating-window.md)]

## Floating windows across restarts

Floating a window is remembered, so the windows you floated are still floating the next time
Whim starts - you don't have to toggle them back one by one.

A window is remembered by its **window class and its exact title**, because a handle doesn't
survive a restart and neither half is enough on its own: the class alone would float every window
of the application, and the title alone changes whenever an unread count or a document name does.
Both come back unchanged when the application restarts.

The list is written twice, on purpose. Whim saves its own state, which is the path you never have
to think about, and it mirrors the list into a file you can open and edit:

```yaml
# <Whim directory>/floating_windows.yaml
floating_windows:
  - window_class: "Chrome_WidgetWin_1"
    title: "Calculator"
  - window_class: "MozillaWindowClass"
    title: "Raindrop - Firefox Developer Edition"
```

Whim reads that file on startup and rewrites it whenever the floating list changes, so editing it
by hand works: add a rule for a window you always want floating, and delete one you don't. The
title has to match exactly, and both values are quoted because window titles routinely contain
colons and quotes.
