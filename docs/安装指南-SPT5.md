# pitFireTeam 安装说明（SPT 5.0.x / EFT 1.3.5.1）

> 适用版本：**SPT 5.0.x**（服务端）+ **Escape from Tarkov 1.3.5.1** 客户端，
> 配合 **BepInXDX 6**。
> 客户端与服务端**必须同时**安装，缺一不可。

---

## 0. 先看这里：安装前请务必备份原有汉化

这个 mod 会**覆盖**服务端的语言文件：

```
SPT_Runtime\user\mods\pitFireTeam-ServerMod\Resources\lang\chs.json
```

如果你之前**自己改过** `chs.json`（或者用了别的汉化补丁），直接安装会把它覆盖掉。
所以请先备份。

### 方式 A：跑备份脚本（推荐）

双击：

```
C:\Game\eft_FireTeam\.tools\backup-before-install.cmd
```

或者在 PowerShell 里：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File C:\Game\eft_FireTeam\.tools\backup-before-install.ps1
```

脚本会把**客户端插件目录 + 整个服务端 mod 目录**（含语言包、队友数据库、
设置文件）完整复制到：

```
C:\Game\eft_FireTeam\.tools\backup\install-<时间戳>\
```

里面还会额外给一份 `lang-snapshot\chs.json` 方便单独取用，
并打印它的 SHA256 方便你日后比对。

### 方式 B：手动只备份语言包

```powershell
$dst = "C:\Game\EFT\SPT_Runtime\user\mods\pitFireTeam-ServerMod\Resources\lang"
copy -Recurse "$dst" "D:\tarkov-backup\lang"
```

只想留一份 `chs.json` 的话：

```powershell
copy "C:\Game\EFT\SPT_Runtime\user\mods\pitFireTeam-ServerMod\Resources\lang\chs.json" "D:\tarkov-backup\chs.json"
```

### 还原

用脚本：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File C:\Game\eft_FireTeam\.tools\restore-from-backup.ps1 -BackupDir 'C:\Game\eft_FireTeam\.tools\backup\install-20261229-202224'
```

不带 `-BackupDir` 会列出所有可用备份让你挑。

手动只还原语言包：

```powershell
copy -Y "D:\tarkov-backup\chs.json" "C:\Game\EFT\SPT_Runtime\user\mods\pitFireTeam-ServerMod\Resources\lang\chs.json"
```

> **还原后必须重启 SPT.Server 和游戏。**

---

## 1. 前置条件

| 项目 | 要求 |
| --- | --- |
| 服务端 | SPT 5.0.x |
| 客户端 | Escape from Tarkov 1.3.5.1 |
| 加载器 | BepInXDX 6（随 SPT 5 自带） |
| 服务端 mod | `pitFireTeam-ServerMod`（在发布包里） |

确认服务端版本：看 `SPT_Runtime\user\mods\` 下的文件结构，
或运行 `SPT.Server.exe` 后看控制台首行。

---

## 2. 安装

1. **关掉游戏和 SPT.Server**（两个都要关）。
   > 服务端 DLL 被进程占用，不关就替换不生效。

2. 解压 `pitFireTeam-1.2.0-spt5.0.x.zip` 到**游戏根目录**（就是 `EscapeFromTarkov.exe`
   所在的那一层）。压缩包里的目录结构已经是对的：

   ```
   <游戏根目录>\
   ├─ BepInEx\plugins\pitFireTeam\                    ← 客户端插件
   └─ SPT_Runtime\user\mods\pitFireTeam-ServerMod\   ← 服务端 mod
   ```

3. **启动服务端**（`SPT_Runtime\SPT.Server.exe`），等它监听 6969 端口。

4. **启动游戏**（`EscapeFromTarkov.exe`）。

5. 主菜单出现 **「我的小队」** 按钮即安装成功。

### 安装不会覆盖什么

发布包里的服务端只有 8 个文件，而实机安装目录有 11 个。差的 3 个是**运行时生成的**：

```
Resources\settings.json
Resources\teammates\<你的ID>.db
Resources\teammates-allegiance\<你的ID>.db
```

它们不在包里，**解压时原样保留** —— 你的小队成员、装备、设置都不会丢。

---

## 3. 首次使用

1. 主菜单点 **「我的小队」**。
2. **添加小队成员**（填昵称、等级、性格等），保存。
3. **给每个成员配装备**（点成员卡片进档案页 → 装备）。
   > 这一步很关键，见下一节。
4. 进对局。队友会出现在你附近并跟随你。

---

## 4. 重要：队友的装备要你自己配

**mod 不会凭空给队友发药品、子弹或武器。** 队友身上有什么，完全取决于你在
「我的小队 → 装备」里给它们配了什么。

| 你想要 | 需要在装备里配 |
| --- | --- |
| 队友能自己治疗 | 急救包 / 手术包 / 兴奋剂 |
| 队友能持续开火 | 武器 **且弹匣内有子弹**（枪本身带弹匣，装配时选对） |
| 队友能打得更准 | 合适的枪械 + 配件 |

### 常见现象与原因

| 现象 | 原因 |
| --- | --- |
| 队友一直趴着不动 | 受伤后想治疗，但身上**没有药** → 治疗永远失败。现在不会再卡住，但建议配药 |
| 队友不打敌人 | 枪里**没子弹**，或没配武器 |
| 队友跟着跟着就掉队 | 队长冲刺太快，队友的路径保持跟不上（mod 会在掉队 80 米时把它传送回来） |
| 队友对你造成伤害 | mod 的友伤规则是**减半不阻止**，站在队友和敌人之间仍会中弹 |

---

## 5. 卸载 / 还原

**完整卸载**：

```powershell
Remove-Item -Recurse -Force 'C:\Game\EFT\BepInEx\plugins\pitFireTeam'
Remove-Item -Recurse -Force 'C:\Game\EFT\SPT_Runtime\user\mods\pitFireTeam-ServerMod'
```

> 服务端 mod 目录里有你的队友数据库，删之前先备份。

**只想换回原来的汉化**：见第 0 节的「还原」。

---

## 6. 出问题时先看这几条

| 现象 | 先查 |
| --- | --- |
| 进不去游戏 / 连不上服务端 | 服务端是不是被关掉了？端口 6969 有没有监听？客户端与服务端版本是否都是 5.0.x |
| 主菜单没有「我的小队」 | 客户端插件目录是否完整（`pitFireTeam.dll` + 资源文件） |
| 队友生成不了 | 服务端 mod 是否装在 `SPT_Runtime\user\mods\pitFireTeam-ServerMod` |
| 队友不动 / 不开枪 | **先检查装备配置**（第 4 节） |

### 日志位置

| 日志 | 路径 |
| --- | --- |
| 客户端 | `BepInEx\LogOutput.log`（每次启动覆盖，**跑完立刻看**） |
| 服务端 | `SPT_Runtime\user\logs\spt\spt<日期>.log` |

正式发布版**默认不打详细诊断日志**（和上游一致，Release 构建里被编译掉了），
所以日志里看不到队友的逐帧状态。想看完整诊断，需要用 **Debug 构建**的客户端 DLL，
届时会出现 `[FollowerAim]`、`[FollowerCombat]`、`[FollowerShot]`、`[MoverMotion]`
这类逐条记录。

---

## 7. 版本记录

| 版本 | 内容 |
| --- | --- |
| 1.2.0-spt5.0.x | SPT 5.0.x / EFT 1.3.5.1 移植版。队友可跟随、开火、找掩体、治疗；含中文本地化 |

完整的移植过程、踩过的坑和 EFT 5.0 架构分析见仓库里的
`PORTING-REPORT-spt5.md`。
