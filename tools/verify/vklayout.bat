@echo off
rem Prints what a C compiler makes of Vulkan's structs, to check Luno's against:
rem run from this directory; it writes layout.txt. The numbers wanted in
rem tests/Luno.Vulkan.Tests/LayoutTests.cs come from here.
rem Needs Visual Studio's C++ tools and the Vulkan SDK's headers.
call "C:\Program Files\Microsoft Visual Studio\18\Community\VC\Auxiliary\Build\vcvars64.bat" >nul 2>&1
if errorlevel 1 exit /b 2
cl /nologo /W0 /I C:\VulkanSDK\1.3.211.0\Include\vulkan vklayout.c >cl.log 2>&1
if errorlevel 1 exit /b 3
vklayout.exe > layout.txt
