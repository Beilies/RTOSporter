# RTOSporter

**面向 STM32 的 FreeRTOS LTS 图形化一键移植工具。**

RTOSporter 为使用 VS Code、CMake 和 `arm-none-eabi-gcc` 的 STM32 开发者提供中文图形界面。选择 FreeRTOS 源码、工程文件夹和芯片型号后，工具会裁剪内核源码、生成配置文件并接入工程。

Windows 下双击即可使用，无需安装第三方依赖，也无需在命令行操作。

## 功能

- **图形化操作**：通过文件夹选择器选路径，下拉选择芯片；高级配置默认折叠。
- **自动匹配端口**：根据芯片选择 Cortex-M3 或 Cortex-M4F 的 GCC 移植目录。
- **按需裁剪内核**：保留常用内核文件、`heap_4.c` 和所选端口；软件定时器源码按配置选择。
- **生成配置和构建文件**：自动生成带中文注释的 `FreeRTOSConfig.h` 和 `freertos.cmake`，并将其接入根目录的 `CMakeLists.txt`。
- **处理中断**：为标准 STM32 模板处理 SVC、PendSV 和 SysTick；检测到自定义中断逻辑时停止并提示。
- **自动备份**：覆盖前备份原配置、中断文件、CMake 文件和旧 FreeRTOS 目录，支持重复运行。
- **高分屏适配**：使用原生 DPI 绘制，界面更清晰。

## 支持的芯片

| 芯片型号 | 内核端口 | 默认堆 | 软件定时器 |
| --- | --- | --- | --- |
| STM32F103C8T6 | ARM_CM3 | 6 KB | 关闭 |
| STM32F103RCT6 | ARM_CM3 | 16 KB | 关闭 |
| STM32F401CCU6 / RCT6 / RET6 | ARM_CM4F | 16 KB | 关闭 |
| STM32F407VET6 / ZGT6 | ARM_CM4F | 32 KB | 开启 |

默认节拍频率为 1000 Hz，优先级数量为 7。堆大小、定时器、节拍和优先级均可在高级配置中调整。可在 [`src/Program.cs`](src/Program.cs) 的 `Chip.All` 中扩充型号。

## 开始使用

### 环境准备

- Windows 10/11，启用系统自带的 .NET Framework 4.8。
- 已下载并解压 FreeRTOS LTS 源码包。
- 已有 STM32 CMake 工程及 `arm-none-eabi-gcc` 工具链。工程根目录需要包含 `CMakeLists.txt`、`Core/Inc` 和 `Core/Src`。
- 请将 `RTOSporter.exe` 和 `RTOSporter.exe.config` 放在同一文件夹，配置文件用于高分屏显示。

### 操作步骤

1. 双击 `RTOSporter.exe`。
2. 点击「浏览文件夹」，选择 FreeRTOS LTS 解压目录或内核目录，再选择 STM32 工程根目录。
3. 选择芯片；如有需要，展开高级配置调整参数。
4. 点击「开始一键移植」，等待日志和完成提示。
5. 在 VS Code 中重新配置 CMake 并构建。参考工程 `FreeRTOS/示例任务.c.txt` 创建任务并启动调度器。

工具会自动接入构建，但应用任务和调度器启动仍由开发者添加。详细说明和恢复方法见 [使用说明](使用说明.txt)。

## 工程接入注意事项

- 工具适配已有启动文件、链接脚本和芯片编译参数的原生 STM32 CMake 工程。多可执行目标工程可在引入生成文件前设置 `FREERTOS_TARGET`。
- CM4F 工程需要正确配置浮点单元和一致的浮点 ABI。已集成其他 RTOS 的工程需要先整理原有构建引用。
- 建议在 CubeMX 的 **SYS → Timebase Source** 中选择空闲定时器作为 HAL 时基。调用 FreeRTOS 中断安全接口的中断，其抢占优先级数值须不小于 5，并保持 `NVIC_PRIORITYGROUP_4`。
- 工具仅自动处理标准空中断模板及指定的 HAL 时基调用；有自定义中断逻辑时会停止，避免覆盖业务代码。
- `FreeRTOS/` 是工具生成目录，重复运行时会重建；原内容和被修改的文件保存在工程的 `FreeRTOS移植备份/` 中。

## 开发与验证

源代码位于 [`src/`](src/)。维护者可运行 [`build.ps1`](build.ps1) 使用 Windows 自带的 C# 编译器生成程序；普通用户无需执行构建脚本。

本地验证覆盖 7 个芯片选项和软件定时器开关，共 14 组；使用实际 LTS 内核进行 ARM 编译及可重定位链接，并检查重复移植、备份和文件占用时的回滚。验证工程使用最小 HAL 声明，**尚未进行开发板运行测试**。详见 [验证结果](tests/验证结果.txt)。

FreeRTOS 源码及其许可证由用户提供的源码包带入；使用和分发时请遵守其中的许可证要求。
