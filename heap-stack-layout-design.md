# Heap-Stack 布局引擎重写设计

> 状态: 设计稿。对应分支 `heap_stack_layout`(基于 `origin/main` @ `1e86b57`)。
> 旧实现(`feature/stacked-layout-plugin`,工作已 stash 在 `stash@{0}`)的经验教训已吸收进本文档;
> 引用旧实现细节时均以 `git show "stash@{0}:..."` 核实过。

## 1. 目标与非目标

### 目标

- 固定数量的"格子"(cell),每格可容纳任意多个窗口;同一时刻每格只显示其"选中"窗口,格内其余窗口以最小化伪状态隐藏。
- 格子几何: 递归右脊。`max_depth = 1` 时即用户确认过的"左 3/5 通高 + 右列上下各 50%"三点布局。
- 命令驱动: 按 cell 序号注册固定命令 `move_to_cell.N` / `swap_with_cell.N`,外加 `cycle` / `cycle.reverse`。
- 新窗口进第一个空格;全满后退化为最后一个格堆叠。窗口关闭后空格经 `Prune` 合并回上层。
- YAML 一行启用,`max_depth` 控制递归深度。

### 非目标

- 拖拽只支持 cell 之间的交换/压栈(见 §5),不做任意坐标的 cell 吸附。
- 不做每格独立几何记忆(不持久化用户调整过的权重)。
- 不动 `SliceLayout` 既有布局(column / row / primary_stack / multi_column / secondary_primary)。

## 2. 几何: 递归右脊

每层 level 的形状固定(与旧实现 `CreateHeapStackLevel` 一致):

```text
Level(n) = ParentArea(isRow: true)
           ├── (3/5) cell(order: 2n)          # 左 3/5,通该区域全高
           └── (2/5) ParentArea(isRow: false)  # 右 2/5,上下分
                     ├── (1/2) cell(order: 2n + 1)   # 上半 = 下一个 cell
                     └── (1/2) Level(n + 1)          # 下半 = 更深一层
最深一层: Level(depth - 1) 的"下半"是普通 cell(order: 2*depth)
```

- cell 总数 = `2 * maxDepth + 1`(左脊每层贡献 2 个 cell,最深处 1 个)。
- `maxDepth` 钳制到 `[1, 6]`;**默认 2**(`HeapStackDefaultDepth = 2`,即 5 格),`HeapStackMaxDepth = 6`。
- 比例 3:2 的一个好处: `3/5` 与 `2/5` 在 100 px 宽的虚拟屏上整除(`Convert.ToInt32(100 * 3/5) = 60`),
  **任何窗口数下各 cell 面积之和都恰好 100%,没有舍入缝隙**。旧的 2/3 比例在 6/7 格时会差 52 px。

### 落位规则(用户确认,已数值验证)

规则: 任何区域都按同一规则再切分——**左 3/5 通高 + 右 2/5 上下各 50%**;只有当区域内窗口数不足以填满
其右列的两格时,才把右列空间让给已有窗口(即"空 cell 被裁掉、权重归还给兄弟")。

已用脚本模拟 `CreateHeapStackArea` + `Prune` + `DoParentLayout`(默认 `maxDepth = 2`,5 格)逐格验证,

| 窗口数 | C0          | C1          | C2          | C3          | C4          |
|--------|-------------|-------------|-------------|-------------|-------------|
| 1      | 0,0 100x100 | -           | -           | -           | -           |
| 2      | 0,0 60x100  | 60,0 40x100 | -           | -           | -           |
| 3      | 0,0 60x100  | 60,0 40x50  | 60,50 40x50 | -           | -           |
| 4      | 0,0 60x100  | 60,0 40x50  | 60,50 24x50 | 84,50 16x50 | -           |
| 5      | 0,0 60x100  | 60,0 40x50  | 60,50 24x50 | 84,50 16x50 | 84,75 16x25 |

关键点(与你的描述一致):

- **3 个窗口**时右列上下各 50%,与"左 3/5 通高 + 右列上下各 50%"三点布局相同。
- **4 个窗口**时右下 cell 分裂,应用 3 保持原有 3/5 宽度(24),右侧 2/5(16)整块归应用 4——
  这正是 `Prune` 裁掉空的 C4 后权重归还的效果,不需要为"4 窗口"写特例。
- **堆叠退化**: 若窗口堆在同一格(如 C0 放 4 个),其余格全空 → C0 拿回 100 x 100,总面积仍为 100%(无缝隙无重叠)。
- **稀疏占用**: 任意非连续占用组合(如只有 C1 有 2 窗)同样由 `Prune` 收敛到满屏,已验证。

### 真实分辨率下的格子尺寸(3:2 比例, maxDepth = 2)

最小格短边 1080p 为 270 px、4K 为 540 px,均远超一个 Windows 标题栏(约 30 px @100% 缩放)。

**为什么默认深度是 2 而不是 3**:每加一层,新 cell 的**宽缩为 0.4、高缩为 0.5**,面积只剩 20%
(旧 2/3 比例下是 1/3 x 1/2 = 1/6,比现在更陡)。深度 3 的终端格在 1080p 只有 123x135,
4K 也只有 246x270——**在 4K 常见的 150% 缩放下(逻辑约 2560x1440)同样不可用**。
深度 3 仍可通过 YAML 显式开启(`max_depth: 3`,7 格),留给大屏 + 低缩放的用户。

### 深度与 cell 数量的对应关系

几何的核心是**每往下一级,剩下 20% 的面积**:第 `n` 级拿走左 3/5 通高(60% 的面积)与右上角
(20%),把余下的 20% 交给第 `n+1` 级。因此每深一级,区域的**宽缩为 0.4、高缩为 0.5**,
新 cell 的面积只剩上一级的 20%。

由此可得 cell 总数 `= 2 * maxDepth + 1`(每层贡献 2 个,最深处再贡献 1 个),`ClampDepth` 把
`maxDepth` 钳制在 `[1, 6]`:

| `max_depth` | cell 数 = 2d+1 | 说明     |
|-------------|----------------|----------|
| 0           | 3              | 被夹到 1 |
| 1           | 3              |          |
| **2(默认)** | **5**          |          |
| 3           | 7              |          |
| 4           | 9              |          |
| 5           | 11             |          |
| 6           | 13             | 上限     |
| 大于等于 7  | 13             | 被夹到 6 |

每个 cell 的归属与尺寸占比如下。`max_depth` 决定取到哪一行——例如 `max_depth: 2` 就是
`C0`~`C4`,`max_depth: 3` 是 `C0`~`C6`:

| cell | 所属层 | 位置        | 占屏宽 | 占屏高  | 占屏面积 |
|------|--------|-------------|--------|---------|----------|
| C0   | L0     | 左 3/5 通高 | 60%    | 100%    | 60%      |
| C1   | L0     | 右 2/5 上半 | 40%    | 50%     | 20%      |
| C2   | L1     | 左 3/5      | 24%    | 50%     | 12%      |
| C3   | L1     | 右 2/5 上半 | 16%    | 25%     | 4%       |
| C4   | L2     | 左 3/5      | 9.6%   | 25%     | 2.4%     |
| C5   | L2     | 右 2/5 上半 | 6.4%   | 12.5%   | 0.8%     |
| C6   | L3     | 终端        | 6.4%   | 12.5%   | 0.8%     |
| C7   | L3     | 左 3/5      | 3.84%  | 12.5%   | 0.48%    |
| C8   | L4     | 终端        | 2.56%  | 6.25%   | 0.16%    |
| C9   | L4     | 左 3/5      | 1.54%  | 6.25%   | 0.096%   |
| C10  | L5     | 终端        | 1.02%  | 3.125%  | 0.032%   |
| C11  | L5     | 左 3/5      | 0.61%  | 3.125%  | 0.019%   |
| C12  | L6     | 终端        | 0.41%  | 1.5625% | 0.006%   |

换算成像素(`gaps` 尚未计入):

| cell | 4K          | 1080p       |
|------|-------------|-------------|
| C0   | 2304 x 2160 | 1152 x 1080 |
| C1   | 1536 x 1080 | 768 x 540   |
| C2   | 922 x 1080  | 461 x 540   |
| C3   | 614 x 540   | 307 x 270   |
| C4   | 614 x 540   | 307 x 270   |
| C5   | 246 x 270   | 123 x 135   |
| C6   | 246 x 270   | 123 x 135   |
| C7   | 147 x 270   | 74 x 135    |
| C8   | 98 x 135    | 49 x 68     |
| C9   | 59 x 135    | 29 x 68     |
| C10  | 39 x 68     | 20 x 34     |
| C11  | 24 x 68     | 12 x 34     |
| C12  | 16 x 34     | 8 x 17      |

**可用性**:一个 Windows 标题栏约 30~40 px 高。1080p 下 `C5`(123 x 135)已勉强可用、
`C7`(49 x 68)开始不可用;4K 下 `C7`(98 x 135)是分水岭,`C9`(39 x 68)不可用。这就是
`HeapStackDefaultDepth = 2`、`HeapStackMaxDepth = 6` 的由来——深度 6 的 `C12` 在 4K 上只有
16 x 34,纯属摆设。4K 往往开 150% 缩放(逻辑尺寸约等于 2560x1440),所以 2K 那一列更值得参考。

### 分裂与深度的关系

分裂**不增加层深**,而是把**最深的 cell 上下对半**,所以格数 +1 而面积减半。它与
`HeapStackMaxCells = 7` 一起决定了实际能拿到多少格:

| 格数         | 最深格 | 尺寸      |
|--------------|--------|-----------|
| 5(初始)      | C4     | 614 x 540 |
| 6(分裂 1 次) | C5     | 614 x 270 |
| 7(分裂 2 次) | C6     | 614 x 135 |

按 `max_depth` 看能分裂几次:

| `max_depth` | 初始格数 | 还能分裂几次                                |
|-------------|----------|---------------------------------------------|
| 1           | 3        | 4 次(但最深格 768 x 540,四次后只剩 48 x 34) |
| **2**       | **5**    | **2 次**                                    |
| 3           | 7        | 0 次                                        |
| 4           | 9        | 0 次(已经超过 7,分裂被禁)                   |
| 5 / 6       | 11 / 13  | 0 次                                        |

注意这里有个**已知的不一致**:`HeapStackMaxCells` 只是分裂的准入门槛
(`CanSplitCell` 里判断 `_stackedCells.Count < 7`),它**不约束 `max_depth` 本身**。
于是 `max_depth: 4` 会得到 9 个 cell(超过 7),同时分裂功能被完全禁用。要让 7 成为真正的
硬上限,得让 `CreateHeapStackLayout` 也拿它夹一次 `maxDepth`——但那样 `max_depth >= 4` 就得
直接报错或夹到 3。

### 已验证的实现要点(来自 stash)

- `Prune` 对显式 cell 的裁空: `StackedArea.CellSize == 0` 时裁掉,权重均分给剩余子树 → 空格自动合并回上层。
- `SetStartIndexes(rootArea, stackedCellSizes?)`: 引擎把每个 cell 的窗口数按 order 顺序传入,`StartIndex` 按**实际 cell 大小**累加(不再依赖 `MaxChildren`)。
- `DoSliceLayout` 对 `StackedArea`: 该 cell 内**所有窗口共享 cell 全矩形**,由引擎决定谁可见、其余按最小化渲染。
- `Areas` 在多个引擎实例间共享,`SetStartIndexes` 必须显式清掉上个引擎遗留的 `CellSize`(旧实现已处理,重写时保留)。
- **`Prune` 与 `SetStartIndexes` 必须成对调用,且 `Prune` 在前**: 裁空后 `SetStartIndexes` 按剩余 cell 累加 `StartIndex`。
  只调后者会让空 cell 以 0 尺寸进入 `DoParentLayout`,**除零异常**(`DivideByZeroException`)。
  调用顺序固定为 `Prune(rootArea)` → `SetStartIndexes(rootArea, cellSizes)` → `DoSliceLayout(...)`。
- **`SetStartIndexes` 的 OverflowArea 兜底会吃掉 cell**: 该函数在遍历到末位 `SliceArea` 时,若树中无 `OverflowArea`,
  会把末位 `SliceArea` **替换**成 `OverflowArea`。堆叠树天然没有 overflow,于是最深一格被吞掉
  (`maxDepth = 3` 只剩 6 格而非 7 格)。旧实现的修法: 末位是 `StackedArea` 时**保留原格**,不替换。

## 3. 数据模型与引擎状态

### 3.1 真相来源: 显式 cell 列表

旧实现把 cell 归属编码进 `_windows` 的顺序 + 区间切分,v2 改为引擎显式持有一条 cell 列表:

```csharp
// SliceLayoutEngine 私有状态
private readonly ImmutableList<ImmutableList<IWindow>> _stackedCells; // 每个 cell 的窗口,按 order
private readonly ImmutableList<IWindow> _windows;                     // 展平视图: 按 cell 顺序拼接
private readonly ImmutableList<IWindow> _minimizedWindows;
private readonly ImmutableList<(IWindow Window, int CellIndex, int WindowIndex)> _minimizedCellOrigins;
```

- 实现选了**直接存窗口**而不是只存计数(初稿写的是 `_cellWindowCounts`)。理由: 计数方案下
  `move_to_cell` / `swap_with_cell` / 拖拽回缩每一步都要在"计数"与"窗口"之间来回换算,
  而直接持有窗口列表后这些操作全是 `ImmutableList.SetItem` / `Add` / `Remove`,且单元测试能直接断言归属。
- `_windows` 是 `_stackedCells` 的**派生展平**(`FlattenCells`),任何改动 cell 的操作都先改 cells 再重建展平。
- 每次构造引擎时先 `Prune` 再把各 cell 的窗口数传给 `SetStartIndexes`,让几何树知道各 cell 占几个窗口槽
  (调用顺序与 overflow 兜底见 §2「已验证的实现要点」)。

> **关键性质(实现时验证)**: 展平是 **cell-major** 的,窗口索引 ≠ 添加顺序。
> 8 个窗口填满 5 格后 3 个溢出到 C0,展平结果是 `[w0, w5, w6, w7, w1, w2, w3, w4]`——
> C0 的 4 个窗口排在最前。因此**不能用"第 N 个加入的窗口"去推断它的位置**,
> 任何按窗口身份查 cell 的代码都要走 `IndexOf` 而非按下标。

### 3.2 Area 树类型

新增 `StackedArea : SliceArea`(旧实现已验证该抽象):

- `CellSize`(`int?`,internal set): 显式 cell 窗口数;`null` 时回退 `MaxChildren` 语义(保持对既有布局透明)。
- `MaxChildren = 0` 表示"不限窗口数的堆叠格"。

## 4. 行为规则

窗口按顺序填 cell:第 `n` 个窗口进第 `n` 个空格(cell 内是栈,顺序落位),超出 `max_depth` 的窗口
**溢出到 C0**(`HeapStackOverflowCell = 0`)—— C0 最大,溢出后仍可读。

- **同格多窗 = 覆盖,不是最小化**:格内每个窗口都拿到该格的**完整矩形**,靠 z-order 决定谁在可见。
  被盖住的窗口仍然是 `Normal`、仍然开着,Windows 自己不管它们。`DoStackedLayout` 已整个删除,
  `DoNormalLayout` 只剩 `DoSliceLayout` 一条路径(它本来就让格内每个窗口占满整格)。
- **z-order 跟随焦点**:`WorkspaceSector.SetWindowPositions` 用 `HWND_BOTTOM` 刻意**不改** z-order,
  所以谁被聚焦谁在上面。焦点落在哪个 cell 由该 cell 的命令决定(见 §9)。
- **最小化会记住来源 cell**:`_minimizedCellOrigins` 记 `(IWindow, int CellIndex)`;
  `MinimizeWindowEnd` 把它恢复到**所在 cell 的栈顶**(`cell.Add(window)`),而不是原深度——
  这是修「还原后立刻又被重新最小化」的关键。
- **空格自动塌缩**:某格空了 `Prune` 会把它裁掉,权重归还给同级,不留洞。

## 5. 命令

| 命令                                        | 作用                                        | 默认键           |
|---------------------------------------------|---------------------------------------------|------------------|
| `whim.slice_layout.window.promote`          | cell 内上浮(堆叠布局下等价于 cycle)         | 无               |
| `whim.slice_layout.window.demote`           | cell 内下沉(堆叠布局下等价于 cycle.reverse) | 无               |
| `whim.slice_layout.window.cycle`            | 切到本格下一个窗口                          | `LCtrl+W`        |
| `whim.slice_layout.window.cycle.reverse`    | 切到本格上一个窗口                          | `LCtrl+LShift+W` |
| `whim.slice_layout.window.move_to_cell.N`   | 把焦点窗口放到第 N 格栈顶                   | 无               |
| `whim.slice_layout.window.swap_with_cell.N` | 把焦点窗口所在格与第 N 格整格交换           | 无               |

- swap 语义 = 交换两个 cell 的**全部内容**(用户明确决策)。
- 分发沿用 `LayoutEngineCustomAction` + `PerformCustomAction` switch;move/swap 的 cell 序号放在 payload(`int`),
  窗口放在基类的 `Window` 字段(`LayoutEngineCustomAction<T>` 只有 `Payload`,**没有** 窗口字段)。
- **v2 改进**: 旧实现只注册 `HeapStackCellCount = 3` 个序号(cell 3+ 不可寻址,属已知限制);v2 按**实际 cell 数**
  循环注册(`ISliceLayoutPlugin.HeapStackCellCount`),最深序号也可寻址。
- 引擎侧 internal 测试钩子(旧实现已验证好用,保留): `GetWindowCellIndices()` 返回窗口 → cell 映射。
  另加 `Windows`(展平视图)与 `FindCellIndex`,供测试按窗口身份查位置——**不能按索引查**(见 §3.1)。

### `promote` / `demote` 在 cell 布局下改为 cycle(已实现)

旧行为按**全局窗口索引**跨 cell 算目标(见 `GetAreaStackForWindowIndex`),在显式 cell 布局下会跳到别的 cell,
语义不对。现改为: `HasExplicitCells` 时 `promote` = `cycle`,`demote` = `cycle.reverse`;非 cell 布局保持原逻辑。

因此用户实际有两套等价的入口: `window.cycle` 与旧的 `window.promote` 在堆叠布局下行为一致。

### cycle 的实现要点

- 栈顶 = 列表**最后一个**。cycle 后目标窗口被 `RemoveAt(target).Add(target)` **压到栈顶**——
  不能用 `RemoveAt(current).Insert(target, window)`,那样当 `targetIndex` 落在末位时目标不会到顶(环绕时会错)。
- cycle 后必须 `nextWindow.Focus()`: 布局显示的是栈顶窗口,若不同步 OS 焦点,就会出现"显示的窗口没有焦点"。
- 这是**当前唯一能切到被堆叠隐藏窗口的途径**——`ILayoutEngine` 没有焦点通知,Alt+Tab 聚焦隐藏窗口时选中项不会同步(见 §9)。

### 命令总数

默认 5 格: 原有 6 条 + cycle 2 条 + (move + swap) × 5 = **18 条**。
`max_depth: 6` 时 13 格 → 34 条。命令面板会变长,但每格都能单独绑 keybind 是刻意的取舍。

## 6. 拖拽语义

用户确认的三条规则:

### 6.1 回缩的精确定义

"回缩" = 窗口重新分配,cell 序号固定不变,内容向前补位。例: `C0=[A,B] C1=[C] C2=[D,E]`,
把 B 从 C0 拖走(压入 C1 栈顶)后: `C0=[A] C1=[B,C] C2=[D,E]`。若 C0 被抽空,
则 `C0=[] C1=[C] C2=[D,E]` → 回缩后 `C0=[C] C1=[D,E] C2=[]`。

实现为一个纯函数:

```csharp
// 把空洞后的 cell 内容向前补位;cell 序号(即几何位置)不变。
private static ImmutableList<ImmutableList<IWindow>> CompactCells(
    ImmutableList<ImmutableList<IWindow>> cells)
{
    // 收集所有非空 cell 的内容,按 cell 序号升序,再依次写回。
}
```

这条规则让 cell 始终保持"紧凑无空洞",也正好与 §2 的落位规则(新窗口进第一个空格)对齐。

### 6.2 读 Ctrl 的实现约束(已查证)

**问题**: `GetKeyState` 挂在 `internal interface IInternalContext.CoreNativeManager` 上,
而 `Whim.SliceLayout` 是独立程序集,拿不到 `IInternalContext`;公开的 `IContext` 只有
`INativeManager`(窗口操作),没有任何读键盘状态的入口。

**已定方案**: 在 `INativeManager` 加一个公开方法,内部转发到已有的 `CoreNativeManager.GetKeyState`:

```csharp
// src/Whim/Native/INativeManager.cs —— 新增
/// <summary>
/// Whether the given key is currently held down.
/// </summary>
bool IsKeyDown(VIRTUAL_KEY key);
```

实现侧(`NativeManager`)转发 `_context.CoreNativeManager.GetKeyState((int)key)`,
沿用 `KeybindHook.cs:101` 已验证的判定式 `(state & 0x8000) == 0x8000`。

引擎用法:

```csharp
bool ctrl = _context.NativeManager.IsKeyDown(VIRTUAL_KEY.VK_CONTROL);
```

### 6.3 时序风险(已实测,可接受)

`MoveWindowToPoint` 是在**松开鼠标时**才被调用的链路:
`WindowMoveEndedTransform` → `MoveWindowToPointTransform` → `MoveWindowToPointInWorkspaceTransform` → 引擎。

若用户**先松 Ctrl 再松鼠标**,此刻读到的 Ctrl 已是松开状态,会退化成普通拖拽。

**2026-10-01 实测结论:没有问题,保持现状。** 在 `MoveWindowToPoint` 里直读
`IsKeyDown(VK_CONTROL)` 就够了,不引入修饰键快照。理由是拖拽手势的实际节奏里
Ctrl 总是最后一个松开的按键——用户要先按住 Ctrl 才开始拖,松手时手指仍压在 Ctrl 上是
默认动作。要触发退化路径需要刻意反序,实测中未出现误判。

备选方案(不再需要,但保留记录):在 `WindowMoveStarted` / `WindowMoved` 事件中提前采样
修饰键快照,这两个事件都存在,见 `WindowMoveStartedTransform.cs` / `WindowMovedTransform.cs`。

### 6.4 引擎侧实现要点

- 目标 cell 由拖拽落点反查:用现有的 `GetWindowAtPoint(point)` 拿到目标 cell 索引
  (内部已有窗口→cell 映射 `GetWindowCellIndices()` 可复用)。
- 源 cell = 被拖窗口所在 cell。落点不在任何 cell 上 → no-op。
- 普通拖拽:交换 `_cells[src]` 与 `_cells[dst]` 两个 `ImmutableList`,然后 `CompactCells`。
- Ctrl 拖拽:从 `_cells[src]` 移除该窗口,`Insert(0, window)` 到 `_cells[dst]`,然后 `CompactCells`。
- 两种手势都只改 cell 归属,不直接改 `_windows` 展平视图(由 §3.1 的派生逻辑重建)。

## 7. YAML 配置

**heap stack 是一级布局类型**,不是 `slice` 的 variant——它有自己的几何、落位规则和命令集,
挂在 `slice` 底下会让 YAML 看起来像普通切片布局。`schema.json` 新增顶层 `HeapStackLayoutEngine` 定义,
并加进 `LayoutEngine.anyOf`:

```yaml
layout_engines:
  entries:
    - type: heap_stack
      max_depth: 2
```

- `max_depth`: 整数,范围 1–6,默认 **2**,schema 描述里写明"每层加 2 格,共 `2 * max_depth + 1` 格"。
- 实现仍复用 `SliceLayoutEngine` 与 `whim.slice_layout` 插件(几何树是同一套 Area 树),只是 YAML 层面独立成类。
- `YamlLayoutEngineLoader` 新增 `CreateHeapStackLayoutEngineCreator`(独立方法,而非 slice variant 的分支)→
  `SliceLayouts.CreateHeapStackLayout(ctx, plugin, id, maxDepth)`,并确保 `whim.slice_layout` 插件已加载(模式同现有分支)。

## 8. keybind 示例(测试 profile 与模板)

已知解析陷阱: keybind 字符串要求 `VK_` 枚举名风格——数字区写 `1`(写 `Num1` 会解析失败),功能区写 `F1`。

```yaml
keybinds:
  - command: whim.slice_layout.window.move_to_cell.0
    keybind: Ctrl+Shift+Alt+1
  - command: whim.slice_layout.window.move_to_cell.1
    keybind: Ctrl+Shift+Alt+2
  - command: whim.slice_layout.window.swap_with_cell.0
    keybind: F1
  - command: whim.slice_layout.window.cycle
    keybind: C
  - command: whim.slice_layout.window.cycle.reverse
    keybind: V
```

## 9. 焦点同步(旧实现遗留缺陷)

问题: `ILayoutEngine` 没有焦点变化通知。用户用 Alt+Tab 聚焦某 cell 的隐藏窗口时,该 cell 的选中窗口不会切换,视觉上"焦点窗口被藏住"。旧实现只能靠 `cycle` 命令自保持同步。

v2 方案(实现时验证可行性):

- 首选: `SliceLayoutPlugin.PostInitialize` 订阅焦点事件(`IContext.Store` 的 window focused 事件流,以实际 API 为准)——命中某 cell 的非选中窗口时,dispatch custom action 把它提升为该 cell 选中窗口。
- 回退: 若事件不可订阅,保持旧实现行为(仅命令路径同步),在用户文档标注限制。

## 10. 已踩过的坑(重写时必看)

- **构建必须用解决方案**: `dotnet build Whim.sln -c Release -p:Platform=x64`。直接构建 `Whim.Runner.csproj` 会 MSB3021(插件拷贝 target 依赖 `$(SolutionDir)`,单项目构建时为 `*Undefined*`)。
- **数值**: `Convert.ToInt32` 是银行家舍入,`Convert.ToInt32(12.5) = 12`;权重乘像素统一走 `DoParentLayout` 现有路径,测试断言别手算期望值(`100 * 2/3` 类比是 67 不是 66)。
- **类型**: `IRectangle<T>` 是接口、`Rectangle<T>` 是 record class,`s.Rectangle == cellRect` 退化为引用比较,必须逐坐标比。
- **隐式 using 关闭**: `Whim.*` 新文件需显式 `using System;` / `using System.Linq;`。
- **CI 门禁**: `dotnet tool run csharpier check <paths>`;`npx --yes markdownlint-cli2 <files>`——MD060 表格列严格对齐,MD040 围栏代码块必须带语言。
- **命令 ID**: 真实标识符是 `whim.core.activate_next_workspace` / `whim.core.cycle_layout_engine.next` 这类全小写点分式,别猜 `whim.workspace.*`。
- **渲染舍入留缝(既有行为,非回归)**: `DoParentLayout` 用 `Convert.ToInt32(Width * weight)` 取整,越深的 cell 累计损失越大——
  6/7 窗口时格子总面积约 9948/10000(差 ~52px),≤5 窗口严丝合缝。单测别断言"恰好 100%",断言不重叠、不越界即可。

## 11. 文件改动清单

| 文件                                                                               | 状态    | 改动                                                                                |
|------------------------------------------------------------------------------------|---------|-------------------------------------------------------------------------------------|
| `src/Whim.SliceLayout/SliceLayouts.cs`                                             | 改      | `CreateHeapStackLayout` / `SplitCellArea` / 深度与上限常量                          |
| `src/Whim.SliceLayout/Area.cs`                                                     | 改      | 新增 `StackedArea`(`CellSize`)                                                      |
| `src/Whim.SliceLayout/AreaHelpers.cs`                                              | 改      | `Prune` 裁空、`SetStartIndexes(rootArea, cellSizes)`、`DoSliceLayout` 支持显式 cell |
| `src/Whim.SliceLayout/SliceLayoutEngine.cs`                                        | 改      | `_stackedCells` 为唯一真相,`_windows` 由 `FlattenCells` 派生                        |
| `src/Whim.SliceLayout/SliceLayoutEngineHelpers.cs`                                 | 改      | cell 管理、三种拖拽手势、分裂、`GetCellOutlines`                                    |
| `src/Whim.SliceLayout/SliceLayoutCommands.cs`                                      | 改      | cycle 两条 + 按 `HeapStackCellCount` 循环注册 per-cell 命令                         |
| `src/Whim.SliceLayout/ISliceLayoutPlugin.cs`                                       | 改      | `HeapStackCellCount` 等插件面                                                       |
| `src/Whim.SliceLayout/SliceLayoutPlugin.cs`                                        | 改      | 命令注册 + 订阅拖动事件画预览                                                       |
| `src/Whim.SliceLayout/SliceLayoutSplitPreviewWindow.xaml{,.cs}`                    | 新增    | Shift 拖动时的 cell 轮廓 overlay                                                    |
| `src/Whim.SliceLayout/Whim.SliceLayout.csproj`                                     | 改      | 引入 XAML 编译                                                                      |
| `src/Whim/Keybind/IKeybind.cs`                                                     | 改      | 新增 `Ctrl` / `CtrlShift`                                                           |
| `src/Whim/Native/INativeManager.cs` + `NativeManager.cs`                           | 改      | 新增 `IsKeyDown(VIRTUAL_KEY)`                                                       |
| `src/Whim.Yaml/schema.json` + `YamlLayoutEngineLoader.cs`                          | 改      | 顶层 `HeapStackLayoutEngine`                                                        |
| `src/Whim/Template/whim.config.yaml`                                               | 改      | 模板同步                                                                            |
| `docs/configure/core/layout-engines.md`                                            | 改      | `## heap_stack` 章节                                                                |
| `docs/_includes/plugins/slice-layout.md`                                           | 改      | 命令表与拖拽说明                                                                    |
| `src/Whim.SliceLayout.Tests/`(7 个新文件 + 1 个改)                                 | 新增/改 | 几何 12 + 引擎/命令/拖拽/分裂 22 等                                                 |
| `src/Whim.Yaml.Tests/Layouts/YamlLayoutEngineLoader_HeapStackLayoutEngineTests.cs` | 新增    | YAML 路径                                                                           |
| `whim-test-config/`                                                                | 新增    | 测试 profile 与 `[PROBE]` 探针                                                      |

## 12. 实施顺序

1. ~~`Area.cs` + `SliceLayouts.cs`: `StackedArea` / `CreateHeapStackArea(maxDepth)` / `GetHeapStackCellCount` + 纯几何单测。~~ **已完成**。
2. ~~`AreaHelpers.cs`: `Prune` / `SetStartIndexes` / `DoSliceLayout` 的显式 cell 支持 + 单测。~~ **已完成**。
   注意: 引擎后续调用这三个函数时必须遵守 `Prune` → `SetStartIndexes` → `DoSliceLayout` 的顺序,
   且 `SetStartIndexes` 需保留末位 `StackedArea`(详见 §2)。
3. ~~引擎 `_cellWindowCounts` + `AddWindow` 落位 + `DoLayout` 选中/隐藏策略 + 单测。~~ **已完成**。
   实现在 `_stackedCells`(存窗口)而非 `_cellWindowCounts`(存计数),理由见 §3.1。
4. 最小化/恢复路径 + 单测。
5. ~~命令(cycle / move_to_cell / swap_with_cell)+ 插件注册 + 单测。~~ **已完成**。
   `promote`/`demote` 在 cell 布局下改为 cycle 的别名,详见 §5。
6. ~~`INativeManager.IsKeyDown` 公开接口。~~ **已完成**。实现转发 `_internalContext.CoreNativeManager.GetKeyState`,
   沿用 `KeybindHook` 的判定式。
7. ~~拖拽:`MoveWindowToPoint` 的交换 / Ctrl 压栈 / `CompactCells` 回缩 + 单测(§6)。~~ **已完成**。
8. ~~YAML loader + schema + 测试。~~ **已完成**。`heap_stack` 是**一级布局类型**(`type: heap_stack`),
   不是 `slice` 的 variant。
9. ~~文档 + 模板 + 测试 profile。~~ **已完成**(§9-§13 除外,那些是可选打磨)。
10. 全量四件套: `dotnet test Whim.sln -c Release -p:Platform=x64` + csharpier + markdownlint + 手动冒烟(`Whim.Runner.exe --dir whim-test-config`)。

## 13. 开放问题

- ~~几何变体~~ **已定(见 §2)**: 左 **3/5** 通高 + 右 2/5 上下各 50%,递归套用;空 cell 由 `Prune` 归还权重,
  4 窗口时"右下格分裂、右侧 2/5 整块归第四个应用"是该规则的自然结果,无需特例。已数值验证。
- ~~默认深度~~ **已定为 2**: 深度 3 的最深处 cell 在任何现实配置下都小于一个标题栏(见 §2 尺寸表)。
- ~~分隔比例~~ **已定为 3:2**: 副作用是整数屏宽下无舍入缝隙。
- ~~溢出落位~~ **已定为 C0**: 溢出的窗口进最大的 cell,而不是最小的那格(否则第 6+ 个窗口既小又看不见)。
- ~~命令注册范围~~ **已定(见 §5)**: 按实际 cell 数注册全部序号(默认 5 格 → 共 18 条命令);
  命令面板偏长是刻意取舍,换来每格都能单独绑 keybind。
- 焦点事件的可行 API 与订阅时机(§9)。
- ~~拖拽语义~~ **已定(见 §6)**: 普通拖拽 = 交换两个 cell 全部应用;Ctrl 拖拽 = 压入目标 cell 栈顶;
  两者都触发回缩(窗口向前补位,cell 序号固定)。读 Ctrl 需先在 `INativeManager` 开 `IsKeyDown`。
- ~~拖拽的 Ctrl 时序~~ **已实测无问题(2026-10-01)**: 在 `MoveWindowToPoint` 直读即可,
  不需要采样修饰键快照。理由见 §6.3。
- `StackedArea.CellSize` 的状态清理: 引擎实例共享 Area 树,重建 `RootArea` 时必须清残留(§2 已记,测试需覆盖)。
- **cell 内循环命令尚未实现**(`cycle` / `move_to_cell.N` / `swap_with_cell.N`): `PerformCustomAction` 目前走的是
  `PromoteWindowInStack`,而它按**全局窗口索引**跨 cell 算目标(见 `GetAreaStackForWindowIndex`),
  在显式 cell 布局下会跳到别的 cell 去,语义不对。第 5 步要把它换成按 cell 内部的循环 / 移动。

## 14. 堆叠语义修订(2026-10-01,实测后)

实测后推翻了初版「隐藏 = 最小化」的设计,改为**覆盖**。

### 14.1 为什么改

初版把 cell 内非栈顶的窗口设成 `Minimized` + 空矩形。用户实际使用后指出两个问题:

1. **已最小化的应用被激活时会「闪现后又被重新最小化」**。原因是恢复时
   `MinimizeWindowEnd` 把窗口放回它原来的深度,上面的窗口又盖住了它,而布局随即把它再次最小化。
2. **拖走 cell 栈顶窗口后,栈里下一个应该可见**,而不是「消失」。

根因是同一个:cell 内的窗口本来就不该被最小化,它们只是被盖住了。

### 14.2 改动

1. **`DoStackedLayout` 整个删除**。原来它把格内非栈顶窗口设成 `Minimized` + 空矩形,
   现在不需要了 —— `DoSliceLayout` 本来就给格内每个窗口整块矩形。
2. **`_minimizedCellOrigins` 的类型从 `ImmutableList<(IWindow, int)>` 保持二元组**,但语义明确为
   「窗口 + 来自哪一格」;`WindowIndex` 字段已删。
3. **`HasExplicitCells` 分流**:堆叠布局和普通切片布局在 `AddWindow` / `RemoveWindow` /
   `MinimizeWindowStart` / `MinimizeWindowEnd` / `MoveWindowToPoint` 上走两条完全不同的路径。

### 14.3 新的语义

- cell 内所有窗口都是 `WindowSize.Normal` + cell 整块矩形,互相覆盖,谁都不被最小化。
- **谁在栈顶由 z-order 决定,而 Whim 的 z-order 跟随焦点**:`SetWindowPositions` 用
  `ShowWindowNoActivate` + `hWndInsertAfter = HWND_BOTTOM` 批量下移窗口(刻意不改 z-order,
  以免抢焦点),布局结束后再 `FocusHandle()` 聚焦焦点窗口。所以「栈顶」≈「焦点所在」。
- 拖走栈顶窗口后该 cell 剩余窗口仍然 `Normal` 且矩形相同,Windows 自然会显示其中 z-order 最高的一个,
  也就是「栈里的下一个」。这正是用户要的行为,且不需要额外的焦点编排。
- 真正被用户最小化的窗口仍走 `DoMinimizedLayout` → `Minimized` + 空矩形,这条路径没变。

### 14.4 测试的连带修正

「隐藏窗口是最小化的」这条不变量没了,受影响的断言:

- `VisibleWindowOf(engine, cell)` → `StackTopOf(engine, cell)`:直接取 cell 里最后一个窗口,
  不再从 `DoLayout` 输出里筛 `Normal`。
- **面积不变式必须按「不同矩形」求和**。同一个 cell 的多个窗口共享矩形,按窗口求和会重复计数
  ——5 窗口 + move_to_cell 的用例从 10000 变成 11000。新增 `DistinctCellArea` 辅助方法。

## 15. 交互语义调整(2026-10-01)

按用户反馈调整了两处交互。

### 15.1 拖拽手势对调

理由:「把窗口放进某个格子」是日常高频操作,「对调两个格子的全部内容」是低频操作,
高频操作不应该藏在修饰键后面。

顺带修掉一个不一致:`MoveWindowIntoCell` 用的是 `Insert(0, window)`,即插到**栈底**,
而 `MoveWindowToCell`(命令版)和 `CycleWindowInStack` 都用 `.Add()` 即栈顶。栈顶是 cell 里
最后一个窗口,也是唯一可见的那个,所以拖拽现在也统一到 `.Add()`。

### 15.2 cycle 的默认键

`window.cycle` 默认 <kbd>Ctrl</kbd>+<kbd>W</kbd>,`window.cycle.reverse` 默认
<kbd>Ctrl</kbd>+<kbd>Shift</kbd>+<kbd>W</kbd>。

这两条是**唯一**带默认键的命令。理由:

- 都带修饰键,不会吞掉用户输入的字母(这是上一轮 `C` / `V` 裸字符踩的坑)。
- 它们不针对任何特定 cell,而 `move_to_cell.N` / `swap_with_cell.N` 的数量取决于 `max_depth`,
  绑哪几个键纯属个人口味,所以全部留空。

实现:`PluginCommands.Add` 本来就有 `keybind` 参数,`PluginManager` 会把插件的
`IPluginCommands.Keybinds` 注册进 `KeybindManager`,用户仍可用 YAML 覆盖。

为此在 `IKeybind` 补了两个常量 —— 原来只有 `Win` / `WinCtrl` / `WinCtrlShift` / `WinShift`,
没有纯 `Ctrl` 组合。

### 15.3 测试的连带修正

- 拖拽测试的 `ctrlDown` 参数语义对调,`Drag_*` 与 `DragWithCtrl_*` 两个方法改名互换。
- 新增 `Drag_LandsOnTopOfTheTargetCellsStack`,锁定「落在栈顶」而非栈底。
- `Drag_LeavesNoGapInTheLayout` 的面积求和改成按不同矩形——普通拖拽现在会让两个窗口
  共享一个 cell 的矩形(同 §14 的原因)。
- 新增 `OnlyTheCycleCommandsHaveADefaultKeybind`,断言只有两条命令带键,且是 Ctrl+W /
  Ctrl+Shift+W。注意 `Keybind.ToString()` 渲染成 `"LCtrl + W"`(带空格),所以断言直接比
  `Mods` 和 `Key` 而不是字符串。

## 16. 实测记录(2026-10-01)

用 `Whim.Runner.exe --dir whim-test-config` 真机跑通,4K 主屏(3840x2160)、`max_depth: 2`、
`gaps` outer/inner 均为 10、18 个真实窗口。日志见 `whim-test-config/logs/whim20261001.log`。

### 16.1 几何:与 §2 设计表一致

探针在每次 `WorkspaceLayoutCompleted` 时调 `DoLayout` 并记录矩形。5 个 cell 全部落位:

| cell | 设计值(§2, 无 gaps) | 实测值(含 gaps)      | 窗口                          |
|------|---------------------|----------------------|-------------------------------|
| C0   | 2304x2160           | 2256x2100 @ 30,30    | WPS Office(栈顶)+ 12 个被叠住 |
| C1   | 1536x1080           | 1494x1035 @ 2316,30  | suspension-renderer           |
| C2   | 922x1080            | 884x1035 @ 2316,1095 | Slack                         |
| C3   | 614x540             | 580x502 @ 3230,1095  | SPM-DEV                       |
| C4   | 614x540             | 580x502 @ 3230,1627  | SPM                           |

18 个窗口里 13 个溢出进 C0,只有栈顶那个是 `Normal`,其余 `Minimized` 到空矩形——
**溢出到 C0 的设计成立**。

### 16.2 命令与 keybind

12 条被探测的命令(`cycle`、`cycle.reverse`、`move_to_cell.0-4`、`swap_with_cell.0-4`)全部注册成功,
`missing=0`,且 keybind 全部绑定(`C`、`V`、`LCtrl+LShift+LAlt+1..5`、`1..5`——**这是第一轮的
临时绑定,已被 §15.2 取代**,最终形态只有 `cycle` / `cycle.reverse` 两条带默认键)。
实按 `C` 触发了 `CycleWindowInStack`,在只有 1 个窗口的 cell 上正确地记了
`Cell 1 only holds one window, so there's nothing to cycle` 并让引擎保持不变。

`swap_with_cell.N` 在焦点窗口本来就在 cell N 时是 no-op,日志为
`Workspace did not change from operation`——符合预期,不是缺陷。

### 16.3 实测暴露的 4 个坑(全部已修)

1. **`whim.config.csx` 的契约不是「全局变量脚本」**。真实契约是
   `#r "WHIM_PATH\whim.dll"` + 各插件 dll,然后 `void DoConfig(IContext context) { ... }` + `return DoConfig;`。
   写错的表现是 `CS0400: 未能找到类型 Whim.DoConfig`。
2. **YAML 必须靠 csx 里的 `YamlLoader.Load(context)` 才会生效**。只写 `whim.config.yaml` 不会被读。
3. **`Logger.Initialize` 在 `doConfig(this)` 之后**(`Context.cs`)。所以 `DoConfig` 里写的一切日志
   都被静默丢弃(`Logger.Debug` 等是 `instance?._logger?...` 空条件调用)。要在这个阶段验证东西,
   得把日志挂到 `WorkspaceLayoutCompleted` 之类的后续事件上。
4. **YAML 里的裸数字会被解析成整数**。`keybind: 1` 让 schema 校验失败
   (`1 is not of type 'string'`),而 `UpdateKeybinds` 在 `!keybinds.IsValid()` 时**整段 return**,
   于是同一个 `keybinds:` 块里合法的 `C` / `V` / `LCtrl+...` 也一起消失,且只在弹出的错误窗里可见。
   纯数字 keybind 必须写成 `keybind: "1"`。

### 16.4 一次未复现的瞬态 NRE

首次成功启动时,探针额外调了一次 `engine.DoLayout(...)`,在 `DoStackedLayout` 抛了 5 次
`NullReferenceException`(启动瞬间 1ms 内)。随后 4 次重启均未复现,且 Whim 自身的布局调用
**从未**报过这个错——只有探针这次「在事件回调里对引擎再调一次 `DoLayout`」的越界调用会触发。

推测根因:`SetStartIndexes` 会**就地改写共享的 Area 对象**(`StackedArea.CellSize`、`SliceArea.StartIndex`),
所以一个被外部持有的旧引擎实例,在更新的引擎实例构造之后,它的 `DoLayout` 并不再稳定。
Whim 自身的代码从不持有旧引擎(一律整体替换),所以这是探针特有的问题,不是用户可见缺陷。
但它意味着:**不要缓存 `ILayoutEngine` 引用并在之后调用 `DoLayout`**,需要时从 workspace 重新取。

### 16.5 手感实测(第二轮,2026-10-01 晚)

第二轮跑的是最终形态(拖拽手势对调 + cycle 默认键),日志同文件,本次启动 14:20:11 起。

探针结果:

- `PROBE-CMD` `missing=0`,12 条命令全部注册。
  `window.cycle` = `LCtrl + W`,`window.cycle.reverse` = `LCtrl + LShift + W`,
  `move_to_cell.0-4` / `swap_with_cell.0-4` 全部 `no-keybind` —— 与 §15.2 的设计一致。
- `PROBE` `engine=Heap stack` —— `type: heap_stack` 在 YAML 路径上确实生效。
- 堆叠相关 `[ERR]` / `[FTL]` **0 条**。本次唯一的错误源是 `FloatingUtils` 的
  "Could not obtain monitor for floating window"(17 条),属于 floating 插件的既有噪音。
  §16.4 那条 NRE 仍是上一轮的旧记录,本轮未复现。

**用户手动验证:拖拽手感正常,未发现先松 Ctrl 再松鼠标导致的误判**(§6.3 结论)。

### 16.6 仍未实测的部分

- 多窗口 cell 上的 `cycle` 实际切换效果(两轮实测里所有 cell 都只有 1 个窗口)。
- `swap_with_cell.N` 改变状态的效果(探测时焦点窗口恰在目标 cell,走了 no-op 分支)。
- 3 层深度(5 格满载)的几何在真实窗口数下未被触发——日常落位规则只填得满前 3~4 格。

### 16.7 开启 bar 后的几何变化(2026-10-01 17:18)

前面 §16.1 的实测**没有开 bar**。补开 `plugins.bar`(`height: 30`)后重测,同一块 4K 主屏
(`scale=150`)、同样 `gaps` outer/inner 10:

| 量               | 无 bar              | 有 bar             | 变化          |
|------------------|---------------------|--------------------|---------------|
| monitor.Bounds   | 3840x2160           | 3840x2160          | 不变          |
| monitor.WorkArea | 0,0 3840x2160       | 0,0 3840x2088      | 高度 -72      |
| C0               | 2256x2100 @30,30    | 2256x1983 @30,75   | y +45,高 -117 |
| C1               | 1494x1035 @2316,30  | 1494x976 @2316,75  | y +45,高 -59  |
| C2               | 884x1035 @2316,1095 | 884x976 @2316,1081 | y -14,高 -59  |
| C3               | 580x502 @3230,1095  | 580x473 @3230,1081 | y -14,高 -29  |
| C4               | 580x502 @3230,1627  | 580x473 @3230,1584 | y -43,高 -29  |

**宽度一个像素都没变**,只有纵向被压缩 —— 这符合预期,因为 bar 只从顶部往下压。

| 量               | gaps 10                | gaps 5              | 变化          |
|------------------|------------------------|---------------------|---------------|
| monitor.WorkArea | 0,0 3840x2088          | 0,0 3840x2088       | 不变          |
| C0               | 2256x2100->1983 @30,75 | 2282x2015 @14,59    | 宽 +26,高 +32 |
| C1               | 1494x976 @2316,75      | 1516x1000 @2310,59  | 宽 +22,高 +24 |
| C2               | 884x976 @2316,1081     | 904x1000 @2310,1073 | 宽 +20,高 +24 |
| C3               | 580x473 @3230,1081     | 598x493 @3228,1073  | 宽 +18,高 +20 |
| C4               | 580x473 @3230,1584     | 598x493 @3228,1580  | 宽 +18,高 +20 |

**把 gaps 从 10 降到 5**(`scale=150`,`10 -> 15 px`、`5 -> 7.5 px`,bar 不变):

三点如实记录:

1. **bar 不需要手动 `AddPlugin`**。`YamlLoader.Load` 里的 `YamlBarPluginLoader.LoadBarPlugin`
   自己会 `AddPlugin(new BarPlugin(ctx, config))`(它必须先把 YAML 的组件转成 `BarConfig`)。
   手动加会编译失败:`CS7036 ... 'barConfig' of 'BarPlugin.BarPlugin(IContext, BarConfig)'`。
   症状是 Whim 进程起来了但**日志一行都不写**、只弹一个 ExceptionWindow —— 很容易误判成卡死。
2. **`DoLayout` 的第一个元素不一定是 cell 0**。`FloatingWindowPlugin` 会用
   `AddProxyLayoutEngineTransform` 把工作区的引擎包成 `ProxyFloatingLayoutEngine`,而它的
   `DoLayout` 先 yield 浮动窗口和最小化窗口,再 yield 内层引擎的状态。探针取 `[0]` 时
   只要有一个浮动窗口就读到了错的矩形。探针现在取**面积最大的 `Normal` 矩形**。
   顺带修正了探针的另一个错误:它之前用的是 `monitor.Bounds`,而 Whim 实际传给引擎的是
   `monitor.WorkingArea`(`WorkspaceSector.SetWindowPositions`),所以以前量不到 bar 的影响。
3. **72 / 45 / 117 这几个数没有完全拆开**。`WorkingArea` 少了 72px,而 C0 只下移了 45px
   (`bar.height: 30` x `scale 150%` = 45 说得通),差的 27px 来源没有追到底 —— 可能是
   `gaps` 与 bar 的重叠处理,也可能叠了任务栏。**绝对矩形里同时含 `gaps` 和 bar 的影响**,
   §2 那张表是引擎自身输出的裸几何,两者不是一回事,不要混用。

4. **gaps 减半,cell 每边各多 10~16 px**。上表里 C0 从 `2256x1983` 变成 `2282x2015`,
   最小格从 `580x473` 变成 `598x493` —— 4K 下最小格的短边仍然远高于标题栏,所以
   gaps 该不该调是口味问题,不是可用性问题。
   顺带可以看出 **gaps 只影响外框,不影响 3:2 的比例**:每个 cell 的宽高比在三组实测里
   都不变(C0 恒为 `约 1.13 : 1`),变的只是绝对尺寸。

## 17. 分裂功能(2026-10-01)

### 17.1 用户需求与最终规则

初版需求:按住 <kbd>Shift</kbd> 拖动时,允许把应用拖进**新的下一 cell**,并且要有边框提示。

第一版实现是"拖到哪个 cell 就劈哪个 cell,沿长边二分"。**实测后用户判定有问题,推翻重做**,
最终规则(§17.4、§17.5):

- 只有拖到**最深的那个 cell** 才分裂,其它位置照常普通拖拽;
- 切分**固定上下五五分**,不再按长边判断左右/上下。

其余两条用户确认的设定不变:边框只在拖动过程中显示(落下不留痕);格数硬上限 7 格。

### 17.2 关键约束:固定层链表达不了"任意位置劈开"

原几何是**固定递归右脊链**,格数只能是 `2·depth+1`(1/3/5/7/9…)。而"把 cell 一分为二"
会产生 5→6 这种**偶数**格数,这条链根本没有对应的树。

解法不是改链,而是**把树从"层链"推广成"任意二叉分裂树"**:

- 劈开 = 把 `StackedArea(order: N)` 换成 `ParentArea(0.5/0.5, StackedArea(N), StackedArea(新))`。
- 所有 `Order` 按 **DFS 前序(左→右,上→下)** 重编号。
- **零回归**:未分裂的层链其 DFS 序恰好就是现有的 `2·level` / `2*level+1` 编号,所以重编号对
  没有分裂过的布局是恒等变换。`AnUnsplitLayout_KeepsItsOriginalNumbering` 锁住这一点。
- `Prune` 天然兼容:空的那一半被裁掉,权重归还另一半 —— 即"某一半空了就自动塌缩"。

### 17.3 被推翻的做法:按长边切分

第一版想"宽 cell 左右分、高 cell 上下分",踩了两个坑:

1. **不能用像素判断长边**。树在引擎构造时就建好,那时还不知道会用哪块屏。第一版退而比较
   "占屏幕的比例",结果 C0 是 `0.6 × 1.0`,`0.6 < 1.0` 永远判成"高",在 16:9 屏上把该左右分的
   C0 上下分了。
2. **补上 16:9 参考屏也不对**。`(宽度占比 × 16)` vs `(高度占比 × 9)` 是个人为约定,换 ultrawide
   或竖屏就不成立,而且 `SplitAndRenumber` 得一路携带宽高,徒增复杂度。

最终**不做长边判断**:`CreateSplitCellPair` 固定 `isRow: false`,永远上下五五分。理由不只是
"用户要求的",而是它和堆叠本身的规则一致 —— 每层都是"左 3/5 + 右 2/5 上下各半",所以分裂
读起来就是"同一条脊再往下走一级",而不是另一种切法。副作用是 `SplitAndRenumber` 不再需要
传播宽高,`HeapStackReferenceWidth/Height` 两个常量一并删掉。

### 17.4 只有最深的 cell 能分裂

引擎侧新增 `LastOccupiedCellIndex()`:从后往前找第一个非空 cell。

- **为什么不是"最后一个 cell 序号"**:尾部空 cell 会被 `Prune` 裁掉,屏幕上没有矩形,用户根本
  落不上去。只放 2 个窗口时 cell 2~4 全空,按序号规则就永远无法分裂。按"最后一个非空 cell"
  则屏幕上能看到的那个最深的格子永远可分。
- **为什么只允许最深**:分裂是"沿脊往下走一级"。允许在中间劈会把 3:2 的链条横着切断,布局
  就不是堆叠了。
- `DragWindowToPoint` 里 Shift 分支**排在 `sourceIndex == targetIndex` 提前返回之前** —— 把窗口
  在自己所在的最深 cell 里来回拖再劈开是有意义的事。
- 不满足条件时**不静默失败**:分别打日志说明"只有最深的 cell 能分"还是"已经到上限了"。

### 17.5 前置条件的撤回:最深 cell 只需要一个窗口

第一版加过一条前置条件:最深 cell 必须 `Count >= 2`,否则不分裂。理由是如果最深 cell 只有被
拖走的那一个窗口,劈开后**上半是空的**,`Prune` 会立刻把空的那半裁掉、权重归还给下半,于是新
cell 的尺寸和原 cell 一模一样(测试里实测到 `Height` 前后都是 25,而不是减半),而格数却 +1 ——
"花掉一个配额,屏幕上看不出任何变化",两次就能把 7 格耗光。

**这条前置条件在实测时被用户否掉了**(`max_depth: 1`、3 个 cell、第 3 个 cell 里只有一个窗口,
按 Shift 拖它却不分裂)。判断:阻止手势是在**替用户做决定**。格数是稀缺的,但屏幕上什么都没变
的分裂**恰恰是诚实的结果** —— 是用户自己的 cell 数不够,而不是布局的 bug。何况这条路径有一个
良性用途:空 cell 留在树里,后面再拖一个窗口进去时它就有位置了,不需要再分裂一次。

所以 `CanSplitCell` 现在只管三件事:`HasExplicitCells`、没到 7 格上限、目标是最深 cell。

`CanSplitCell` 仍然保留为独立判定,`DragWindowToPoint` 和 `GetSplitPreviewRectangle` 共用 —— 它现在
回答的是"这次落点会不会分裂",而不是"分裂是否值得"。

塌缩这件事改由 **提示框如实反映**:`GetSplitPreviewRectangle` 返回的是分裂后引擎真正算出来的
矩形,所以当上半会空掉时,高亮框就画成整个 cell 的大小,和原 cell 一模一样。用户在下鼠标之前就
能看见"这次分裂不会让出空间",而不是分裂完才发现。

### 17.6 格数成为运行时状态

- `SliceLayoutEngine` 的私有构造多接一个 `ParentArea? rootArea` 覆盖参数;只有分裂会传,
  其余改动一律复用原树(`rootArea ?? engine.RootArea`)。
- 树结构变了 → `Order` 变了 → 只能重建树。`SplitAndRenumber` 每次都造新的 `StackedArea` 记录,
  顺带避免了共享可变状态。
- 硬上限 `SliceLayouts.HeapStackMaxCells = 7`,**刻意小于** `GetHeapStackCellCount(HeapStackMaxDepth)`
  (=13):格子要够大才值得分,深度 3 的最深处格子已经比标题栏还小。

### 17.7 分裂不做 CompactCells

普通拖拽和 Ctrl 拖拽最后都会 `CompactCells` 回缩。**分裂不能**——分裂的本质就是"新 cell 停在
树说的那个位置上",一旦回缩就立刻被撤销。

连带影响:`_minimizedCellOrigins` 里记的 cellIndex 必须跟着重映射(`> targetIndex` 的 +1),
否则最小化的窗口会被还回错误的格子。`MinimizedWindowsFollowTheirCellDownWhenASplitPushesIt` 覆盖。

注意这也意味着:普通拖拽会把分裂出来的 cell 往前压。测试里 `StackOntoDeepestCell` 必须普通拖一次,
所以每次分裂前都要重新准备一次栈。

### 17.8 手势与提示框

- 引擎暴露 `GetSplitPreviewRectangle(window, point, rectangle, monitor)`:纯函数,建一个分裂后的
  引擎、`DoLayout` 拿到该窗口的矩形就丢弃,不提交任何状态。只有 `CanSplitCell` 为真才返回矩形,
  否则返回 null —— 在不能分裂的 cell 上画边框就是骗人。
- 引擎还暴露 `GetCellOutlines(rectangle, monitor)`:按 cell 顺序返回**屏幕上**各个 cell 的矩形,
  **最深 cell 是最后一项**。它直接调 `PrunedRootArea.DoParentLayout` 而不是走 `DoLayout`,因为
  `DoLayout` 尾部会附加最小化窗口,而那些窗口在自己的条带上、和 cell 无关。同一 cell 的多个窗口
  共享矩形,所以按顺序去重即可。
- 提示框是 `SliceLayoutSplitPreviewWindow`——`Whim.SliceLayout` 本来就 `UseWinUI=true` 且引用了
  Whim,所以插件自己开透明 overlay 即可,**不用改核心 Whim,也不和 `Whim.LayoutPreview` 耦合**。
  窗口铺满工作区(物理像素),边框用 `scale` 换算后摆在 Canvas 里,和 `LayoutPreviewWindow` 同一套做法。
  `SetWindowExTransparent` 保证不吃点击,否则拖拽会打在 overlay 上。
- XAML 里的 Canvas 是空的,边框全部在代码里建:`Children.Clear()` 之后按 cell 数量重新加,这样
  格数变化不需要额外维护。三个 `SolidColorBrush` 是静态字段,普通 cell 半透明白色细线、最深 cell
  亮青色粗线、会新建的 cell 蓝色粗线。
- 插件在 `PreInitialize` 订阅 `WindowMoved` / `WindowMoveEnded` / `WindowFocused`,窗口懒创建。

**为什么要画全部 cell 轮廓**:第一版只在分裂预览矩形上画一个框,用户看不出自己落在哪个 cell 上,
也就无从判断"哪个才是最深 cell"—— 而这恰恰是分裂的前置条件。加上轮廓后,按住 Shift 的瞬间
整个布局就摊开在眼前,最深的那格被高亮出来,新 cell 的位置再叠一层蓝色。这也顺带解决了
`HeapStackMaxCells` 到达上限后用户不知道为什么 Shift 没反应:轮廓照样出现,只是没有高亮框。

### 17.9 测试

- `HeapStackSplitGeometryTests`(12 个):固定上下切分、DFS 编号、3:2 脊不被切断、空半塌缩、
  兄弟格不动、两次分裂、目标不存在。
- `HeapStackSplitTests`(22 个):只有最深 cell 分裂、单窗口 cell 也分裂(`max_depth: 1` 的实测
  回归)、不回缩、其余位置照常堆叠、上限回退、Ctrl 优先、最小化来源重映射、预览矩形的正确性与
  无副作用,以及 `GetCellOutlines` 的 5 个:每格一个矩形、最后一项是最深 cell、栈只算一次、
  非堆叠布局为空、无窗口时为空。
- 写测试时踩到的坑:`CentreOfCell` 用 `Single` 会在目标 cell 有两个窗口时抛异常(同 cell 的
  窗口共享矩形,用 `First` 即可);`StackOntoDeepestCell` 把修饰键设成"无 Shift"后必须由
  `SplitDeepestCell` 自己重新设回 Shift,否则分裂根本没发生 —— 引擎日志会打出来。
- `CreateSut` 原本写死 `HeapStackDefaultDepth`,报 `max_depth: 1` 的场景需要它可配置;注意
  `HeapStackDefaultDepth` 是 `uint`,可选参数要写 `uint?` 才能 `??`。

### 17.10 已知限制

- `move_to_cell.N` / `swap_with_cell.N` 的命令是在插件初始化时按**初始**格数注册的。分裂到 6/7 格后
  多出来的格子没有对应命令(引擎侧 `MoveWindowToCell` 会正确拒绝越界索引,不会出错,只是绑不上)。
- 空的分裂半会塌缩,所以"分裂了一个只有单个窗口的最深 cell"在屏幕上完全看不出来,只白花一格。
  §17.5 记了这是刻意选择,提示框会如实反映,但用户仍然只能事后从格数上察觉。
- 边框颜色/粗细写死在代码里,没有走配置。
- 7 格封顶意味着最深 cell 最多被二分两次:4K 下 C4 是 614x540,两次之后第 7 格只有 614x135。
- **未实测**:7 格封顶、两半比例在真实 DPI 缩放下的观感、三种边框颜色在实际背景下的可辨识度。

## 18. 常驻 cell 轮廓(2026-10-01)

### 18.1 需求

上一轮做完拖拽时的轮廓提示后,剩下的缺口是:**不按住 Shift 时,用户仍然看不出哪个 cell 是最深
的**。而"只有最深的 cell 能分裂"(§17.4)正是分裂的前置条件。

已有的 `Whim.FocusIndicator` 能指出**当前在哪个 cell** —— 它订阅 `WindowFocused`、用
`DwmGetWindowRectangle` 画框,而堆叠布局里同 cell 的所有窗口拿到同一个矩形,所以那个框恰好
等于 cell 轮廓(只差 gaps 的内缩)。但它答不了"哪个最深",也画不出其它 cell。

### 18.2 决策

| 选项                               | 结论                                                                  |
|------------------------------------|-----------------------------------------------------------------------|
| 常驻全 cell 轮廓 + 最深格高亮      | **采用**                                                              |
| 只高亮最深格                       | 否 —— 看不出其它 cell 在哪                                            |
| 给 `FocusIndicator` 加深度配色     | 否 —— 它不认识布局引擎,要么改核心接口要么让 SliceLayout 接管,耦合最重 |
| YAML 配置项 / 默认开               | 否 —— 改用命令切换                                                    |
| 命令 `window.toggle_cell_outlines` | **采用**                                                              |

命令而不是 YAML 的理由:这是一个**会话内的偏好**而不是配置,用户在拖不动的时候才会想开它,
而 YAML 要重启才生效。

### 18.3 实现

- **复用** `SliceLayoutSplitPreviewWindow`,没有新窗口类型。`Update`(拖拽)和
  `ShowCellOutlines`(常驻)都收敛到同一个私有 `Render`。
- 视觉语言三档:普通 cell 半透明白 1px、**最深 cell 亮青 2px**、聚焦 cell 白色 2px。
  聚焦那一档画在最后,于是当焦点正好在最深格时它盖住青色 —— 这正是最常见的情况。
- 引擎新增 `GetOutlineIndexForWindow(window)`。**注意它返回的是 `GetCellOutlines` 列表里的下标,
  不是 cell 序号** —— `Prune` 裁掉空 cell 之后两者会错位(5 格 3 窗时 cell 2 的轮廓下标仍是 2,
  但中间一空就未必)。`GetOutlineIndexForWindow_PointsAtTheCellsRectangle` 逐个窗口断言
  `outlines[index] == 该窗口的矩形`,把这个不变量锁住。
- 插件订阅 `WorkspaceLayoutCompleted` 和 `WindowFocused`。**拖拽期间(`_isDragging`)常驻轮廓让位**,
  由 `WindowMoved` 独占那个窗口;`WindowMoveEnded` 再把常驻的恢复回来。
- z-order:拖拽时挂到被拖窗口之上(`anchorWindow?.Handle`);色块/常驻轮廓没有锚点时用
  `default(HWND)`,也就是 0 = `HWND_TOP` —— 见 §18.4 第 3 条的更正。

### 18.4 踩到的坑

1. **`Pickers.PickActiveWorkspace()` 的返回形状和别的 picker 不一样**:它是
   `PurePicker<IWorkspace>`(直接给 workspace),而 `PickMonitorByWorkspace` 是
   `PurePicker<Result<IMonitor>>`。两者不能串在同一个 `if` 链里,否则 `TryGet` 编译不过。
2. **`PluginCommands.Commands` 里是插件相对 id**(`.window.toggle_cell_outlines`),
   `Keybinds` 里才是完整 id(`whim.slicelayout.window.cycle`)。写断言时别搞混。
3. ~~**`hwndInsertAfter: null` 已经是 HWND_TOP**~~ —— **这是错的,已更正**。
   `DeferWindowPosState` 里是 `hwndInsertAfter ?? new(1)`,而 `new(1)` 是 **HWND_BOTTOM**,
   传 `null` 会把 overlay 埋到所有窗口底下(用户看到的“按住 Shift 没反应”有一半是这个)。
   要 `HWND_TOP` 就传 `default(HWND)`(零句柄)。而 `HWND` 在
   `src/Whim/Native/HWND.cs` 里构造函数是 `internal`,插件里**根本没法** `new HWND(-1)`
   或 `new HWND(0)`,只能用 `default`。

### 18.5 未实测

- 三档边框叠在深色/浅色应用上的可辨识度。
- 常驻轮廓的刷新频率:`WorkspaceLayoutCompleted` 在每次布局变动时触发,拖拽窗口时会很频繁 ——
  没测过是否有可见开销。
- 轮廓与 `Whim.FocusIndicator` 的红框叠在一起时的观感。

## 19. 浮动窗口持久化(2026-10-02)

### 19.1 问题

`Whim.FloatingWindow` 原本只把浮动窗口记在内存里(Whim 自己的 state)。后果是:重启之后
所有浮动窗口全部回到布局里,用户得一个个重新 `Toggle window floating`。

### 19.2 方案:窗口类 + 标题精确匹配,双写

句柄活不过重启,所以规则是 `(WindowClass, Title)` 这一对:

- **只用窗口类太粗** —— `Chrome_WidgetWin_1` 会把该应用的**所有**窗口都浮起来。
- **只用标题太脆** —— 标题会变(未读数、正在输入的文档名)。
- 两者一起就足够稳:应用重启后窗口类和标题都原样回来。

写入两条路径,故意冗余:

1. **Whim 自动 state**(`SaveState`/`LoadState`)—— 正常路径,用户什么都不用做。
2. **手写可编辑的 YAML 镜像** —— `Whim 目录/floating_windows.yaml`,启动时读、列表变化时重写。

镜像存在的理由是可见性:用户得能打开文件看一眼「到底哪些窗口在浮」,并且能手动加一条规则
(比如某个总是要浮的窗口,还没启动就想先登记)。序列化在
`src/Whim.FloatingWindow/FloatingWindowRules.cs` 里手写,**不拉 `Whim.Yaml` 依赖** ——
那个文件住在 config 旁边而不是 config 里面,让浮动插件反向依赖 YAML 插件会把分层倒过来。
格式是固定的,所以只需要一个极简 parser;唯一要小心的就是引号 —— 窗口标题里经常同时出现
冒号和引号,所以所有值一律双引号 + 转义。

### 19.3 匹配的语义

`FloatingWindowRule.Matches` 是 `OrdinalIgnoreCase` 比窗口类、`Ordinal` 比标题。
窗口类大小写在不同应用间不统一(有的给 `Chrome_WidgetWin_1`,有的给 `MozillaWindowClass`),
而标题是用户可见的、大小写敏感的,所以两边策略不同。

## 20. Shift 色块(FancyZones 风格)(2026-10-02)

### 20.1 为什么不是「按住 Shift 描边」

一开始的实现是:按住 Shift 时用**描边**把每个 cell 画出来。这个在拖拽时是对的 ——
窗口还在底下可见,用户要的是「我现在悬在哪个格子上」。但**不拖拽只按 Shift** 的时候,
底下没有窗口可供瞄准,用户要读的是「这个布局长什么样」,描边给出的信息不够。

所以按住 Shift(不拖拽)改成 **PowerToys FancyZones 风格色块**:每个 cell 一块半透明填充,
左上角标序号 `C0`/`C4`,中间标 `宽x高`,最深的那格额外标「可分裂」并且用青色边框 +
青色填充单独挑出来。填充透明度刻意压得很低(alpha 64/255 ≈ 25%),底下窗口必须还能看清 ——
重点是读布局,不是挡住布局。

### 20.2 触发方式:50ms 轮询

`KeybindHook` 只有 `WM_KEYDOWN`/`WM_SYSKEYDOWN`,**没有 key-up**,而且 `internal`,
插件拿不到。所以色块只能轮询 `INativeManager.IsKeyDown(VK_SHIFT)`:

- `DispatcherQueue.GetForCurrentThread()` 在 `PreInitialize` 里拿,拿不到就只失去色块
  (拖拽预览和常驻轮廓都不依赖定时器,照常工作)。
- 间隔 50ms:够快,按住一秒不会觉得迟钝;够便宜,一次 `GetKeyState` 而已。
- **只在状态跳变时动作**(`shiftDown == _zonesVisible` 就直接 return)。否则按住 Shift
  一秒钟会把 overlay 重画 20 次。

真正的修法是给 `KeybindHook` 加 key-up 并把它暴露给插件,但那要改核心,本轮没做。

### 20.3 overlay 的四个坑(叠加,每一个单独都足以让色块完全不可见)

1. **XAML 资源根本没进输出目录**。`Whim.Runner.csproj` 的 `CopySliceLayoutAfterBuild`
   只拷了 dll,没拷 `.xaml`/`.xbf`,于是 `Application.LoadComponent` 抛 `XamlParseException`,
   色块/描边/拖拽预览**从来没有成功显示过一次**。修法照抄 `FocusIndicator`/`LayoutPreview`
   那两段(`SliceLayoutSourceFile`/`SliceLayoutDestinationFile`)。
2. **拿不到引擎**。`WorkspaceUtils.GetActiveLayoutEngine(workspace) is not SliceLayoutEngine`
   永远成立 —— floating / gaps 插件会把引擎包成 `ProxyFloatingLayoutEngine`/`GapsLayoutEngine`。
   修法:`workspace.GetActiveLayoutEngine().GetLayoutEngine<SliceLayoutEngine>()`
   (`BaseProxyLayoutEngine.GetLayoutEngine<T>` 递归穿透代理链)。
3. **overlay 被 Whim 当成普通窗口排版**(日志里能看到
   `WinUIDesktopWin32WindowClass:Whim Slice Layout Split Preview` 出现在布局中)。
   修法:`PreInitialize` 里 `_context.FilterManager.AddTitleMatchFilter(SliceLayoutSplitPreviewWindow.WindowTitle)`。
4. **overlay 被压到 z 序最底**。见 §18.4 第 3 条:`hwndInsertAfter` 传 `null` 是
   `HWND_BOTTOM`,必须传 `default(HWND)`。

### 20.4 坐标:画布原点不是窗口原点

cell 矩形是**绝对屏幕坐标**,但要画在 overlay 自己的坐标系里,而那个坐标系从
**client area** 算起 —— 不是 window rect。WinUI 窗口有 caption 和不可见的 resize border,
而 `DeferWindowPos` 会按 `GetWindowOffset`(`GetWindowRect - DwmGetWindowRectangle`) 把窗口
挪一下做补偿,所以 client area 不会落在请求的位置上。

于是加了 `INativeManager.GetClientAreaOrigin(HWND)`(`DwmGetWindowRectangle` 之后,
再 `ClientToScreen`),失败返回 `(0,0)`;`AddBorder`/`AddZone` 里
`Canvas.SetLeft(x, (rectangle.X - origin.X) / scale)`。另外 **`Show()` 必须排在
`ShowZones`/`Render` 的最前面**:窗口没定位好就量 client 原点,量到的是上一次的位置。

`ClientToScreen` / `POINT` **CsWin32 没有 surface**(仓库里没有别的代码引用它),
所以在 `NativeManager` 里手写了 `[LibraryImport("user32.dll")]` + 自己的 `NativePoint`
(要显式 `LayoutKind.Sequential`)。

### 20.5 实测验证(2026-10-02)

用临时日志把 `ShowZones` 算出来的每个 canvas 位置打出来,和引擎给的矩形逐个对齐:

| cell | 引擎矩形(绝对像素)         | 画出来的 canvas(left, top, w, h, DIP) |
|------|----------------------------|---------------------------------------|
| C0   | (0, 0) 2304x2088           | 0, 0, 1536, 1392                      |
| C1   | (2304, 0) 1536x1044        | 1536, 0, 1024, 696                    |
| C2   | (2304, 1044) 922x1044      | 1536, 696, 614.67, 696                |
| C3   | (3226, 1044) 614x522       | 2150.67, 696, 409.33, 348             |
| C4   | (3226, 1566) 614x522(最深) | 2150.67, 1044, 409.33, 348            |

再取屏幕像素反查填充颜色:底色 `17/17/17` 的位置变成 `13/43/77`,而
`0.75 * 17 + 0.25 * (0,120,255) = (12.75, 42.75, 76.5)` —— 完全吻合,
说明色块确实以 25% alpha 画在了引擎说的位置上。

**「没画到」的那块矩形其实是被别的窗口盖住了**:`GetTopWindow` + `GetWindow(GW_HWNDNEXT)`
走了一遍 z 序,overlay 在第 20 位,它上面有 `suspension-renderer`(TOPMOST 的小窗)、
一个 Slack 弹窗、以及 Whim 自己的 `Whim Focus Indicator`。这些区域采样前后当然不变。

### 20.6 已知残留

- **overlay 不是 TOPMOST**。Whim 没有任何 topmost 概念(`Win32WindowFlags` 里没有这一项,
  `IContext.CreateWindow` 也不收 flags),而 `HWND` 构造函数是 `internal`,插件里没法
  构造 `new HWND(-1)`。所以 TOPMOST 弹窗会盖住色块的一部分。要修得动核心。
- **`Palette` 是嵌套静态类,不是窗口自己的静态字段**。静态字段会让 `beforefieldinit` 类型在
  **任何**静态字段被读时(含 `WindowTitle`)就跑静态构造,连带激活 WinRT 的 `Microsoft.UI.Colors`,
  测试进程里直接 `REGDB_E_CLASSNOTREG`。放进嵌套类之后,`WindowTitle` 可以安全地写进断言。
