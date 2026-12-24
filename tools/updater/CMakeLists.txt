cmake_minimum_required(VERSION 3.20)
project(djcat-updater C)

# 运行库编进去：它把自己单独复制到 %TEMP% 里运行，旁边没有 vcruntime140.dll，没装过 VC++ 运行库的电脑上会起不来。
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded$<$<CONFIG:Debug>:Debug>")

# WIN32：从 Windows 的「应用」里点卸载时直接启动它，控制台程序会先闪出一个黑窗口。
# updater.manifest：卸载时的对话框用新版控件，高分屏上不发虚。
add_executable(updater WIN32 updater.c)
# version: GetFileVersionInfo/VerQueryValue，反弹窗拦截改产品名时读取现有版本资源。
target_link_libraries(updater PRIVATE shell32 advapi32 user32 version)

if(MSVC)
    target_sources(updater PRIVATE updater.manifest)
    # 入口仍是 wmain：wWinMain 拿到的是没拆开的命令行。
    target_link_options(updater PRIVATE /ENTRY:wmainCRTStartup)
    target_compile_options(updater PRIVATE /W4 /utf-8)
    # Every _vsnwprintf/wcsncat call is length-bounded explicitly; the _s
    # variants would only bury real warnings under C4996.
    target_compile_definitions(updater PRIVATE _CRT_SECURE_NO_WARNINGS)
    set_target_properties(updater PROPERTIES LINK_FLAGS "/MANIFESTUAC:\"level='asInvoker' uiAccess='false'\"")
else()
    target_compile_options(updater PRIVATE -Wall -Wextra)
    target_link_options(updater PRIVATE -municode)
endif()
