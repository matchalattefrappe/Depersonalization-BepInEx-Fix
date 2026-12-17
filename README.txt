BepInEx for Depersonalization (Unity 6 fix)
===========================================

What this is
------------
BepInEx 6 (IL2CPP, bleeding edge be.793) with one fixed file, so BepInEx
plugins work on the current Unity 6 version of Depersonalization
(Unity 6000.0.64f1). The old "BepInEx plugin support" Workshop item no longer
works with this game version.

Without the fix, the game crashes as soon as any plugin loads with:
  System.AccessViolationException ... MetadataCache_GetTypeInfoFromTypeDefinitionIndex_Hook.Hook

Windows only. Not supported on Mac. (Steam Deck/Linux users have reported
running BepInEx with the launch option WINEDLLOVERRIDES="winhttp=n,b" %command%
under Proton, but this package has not been tested there.)


Installing
----------
1. If you are subscribed to the old "BepInEx插件支持" Workshop item,
   unsubscribe from it first.

   If you got this from the Steam Workshop, the files are in:
     ...\steamapps\workshop\content\1477070\<this item's ID>\
   (the ID is the number at the end of the Workshop page's address).
   Steam does not place them in the game folder for you; do step 2.

2. Copy everything in this package's folder into the game folder,
   the folder that contains Depersonalization-Release.exe and GameAssembly.dll.
   Typically:
     ...\steamapps\common\Depersonalization\
   Allow Windows to merge folders.

3. Launch the game. The FIRST launch takes several minutes while BepInEx
   prepares itself (a black console window shows its progress). This is normal.
   Later launches are fast.

4. You should see in the console window:
     [Message:   BepInEx] Chainloader startup complete

Put BepInEx plugins (such as XUnity.AutoTranslator) in BepInEx\plugins.


Uninstalling
------------
Delete from the game folder: winhttp.dll, doorstop_config.ini,
.doorstop_version, the dotnet folder and the BepInEx folder.


Notes
-----
- The warning "Class::Init signatures have been exhausted, using a substitute!"
  is expected on this game and harmless.
- BepInEx\config\BepInEx.cfg ships with UnityLogListening = false (copying the
  game's own log messages into BepInEx's log). It is off as a precaution; it
  isn't needed for plugins to work.
- The black console window shows what BepInEx is doing. To hide it, set
  Enabled = false under [Logging.Console] in BepInEx\config\BepInEx.cfg.
  Errors are still written to BepInEx\LogOutput.log.
- If a game update breaks BepInEx again, please report it on the mod page with
  the contents of BepInEx\LogOutput.log and ErrorLog.log (if present).
- Updating BepInEx yourself will overwrite the fixed
  BepInEx\core\Il2CppInterop.Runtime.dll and bring the crash back.


What was changed (and why)
--------------------------
Only BepInEx\core\Il2CppInterop.Runtime.dll (Il2CppInterop 1.5.3, the version
bundled with BepInEx be.793) is modified. Everything else is unmodified BepInEx.

Il2CppInterop hooks the IL2CPP function
MetadataCache::GetTypeInfoFromTypeDefinitionIndex(int index). It finds it by
following calls from the il2cpp_image_get_class export. In this game's
GameAssembly.dll, that search stops one step early, at GetTypeInfoFromHandle,
a small wrapper of the form:

    sub rsp, N
    call GetIndexForTypeDefinitionInternal
    mov ecx, eax
    add rsp, N
    jmp GetTypeInfoFromTypeDefinitionIndex

The wrapper takes a handle (pointer) rather than an index, so the hook is
handed the wrong kind of argument and the game crashes the first time a type is
registered (first plugin load, or BepInEx's Unity log listener).

The fix adds one small method, FollowHandleToIndexWrapper, which checks whether
the found function has exactly this wrapper byte pattern and, if so, follows
its final jump to the real GetTypeInfoFromTypeDefinitionIndex. Functions that
don't match the pattern are returned unchanged. The fix was applied by IL
patching the official 1.5.3 DLL; the patching program's source is in
PATCH_SOURCE (it uses Mono.Cecil, MIT license, https://github.com/jbevain/cecil).

Upstream source of the unmodified library:
  https://github.com/BepInEx/Il2CppInterop (tag v1.5.3)


Licenses
--------
BepInEx: GNU LGPL 2.1        - https://github.com/BepInEx/BepInEx
Il2CppInterop: GNU LGPL 3.0  - https://github.com/BepInEx/Il2CppInterop
  (LGPL 3.0 builds on the GNU GPL 3.0: https://www.gnu.org/licenses/gpl-3.0.txt)
See the LICENSES folder.


简体中文说明
============
适用于当前 Unity 6 版本《人格解体》的 BepInEx 6（IL2CPP, be.793），
修复了旧版"BepInEx插件支持"在新版本游戏中加载任何插件时崩溃的问题
（AccessViolationException ... MetadataCache_GetTypeInfoFromTypeDefinitionIndex_Hook）。
仅支持 Windows。

安装：
1. 如果订阅了旧的"BepInEx插件支持"，请先取消订阅。
2. 将本文件夹内的全部内容复制到游戏根目录
   （含有 Depersonalization-Release.exe 和 GameAssembly.dll 的文件夹），合并文件夹。
   从创意工坊订阅的话，文件位于 ...\steamapps\workshop\content\1477070\<本物品ID>\，
   Steam 不会自动放入游戏目录，需要手动复制。
3. 启动游戏。首次启动需要几分钟（黑色控制台窗口显示进度），属正常现象。
4. 控制台出现 "Chainloader startup complete" 即安装成功。插件放入 BepInEx\plugins。

卸载：删除游戏目录中的 winhttp.dll、doorstop_config.ini、.doorstop_version、
dotnet 文件夹和 BepInEx 文件夹。

说明：
- "Class::Init signatures have been exhausted" 警告在本游戏中属正常，可忽略。
- 唯一修改的文件是 BepInEx\core\Il2CppInterop.Runtime.dll（基于官方 1.5.3），
  修改原理与源码见上方英文说明及 PATCH_SOURCE 文件夹。
- 自行更新 BepInEx 会覆盖此修复文件，导致崩溃重新出现。
