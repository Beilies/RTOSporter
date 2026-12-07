# 检查工具是 ARM 工具链的 nm；脚本公开可审计，不运行自带 EXE。
execute_process(COMMAND "${NM}" --defined-only "${ELF}" OUTPUT_VARIABLE _symbols ERROR_VARIABLE _error RESULT_VARIABLE _rc)
if(NOT _rc STREQUAL "0")
    message(FATAL_ERROR "无法读取固件符号表：${ELF}\n${_error}")
endif()
string(REPLACE "\r" "" _symbols "${_symbols}")
foreach(_handler IN LISTS REQUIRED_IRQS)
    if(NOT _symbols MATCHES "(^|\n)[0-9A-Fa-f]+[ \t]+T[ \t]+${_handler}(\n|$)")
        message(FATAL_ERROR "中断 ${_handler} 缺失或不是强符号；可能未链接中断对象，已阻止本次构建。")
    endif()
endforeach()
# 未回收的备用函数不代表改名失效；关闭 GC、可重定位链接时可能合法存在。
message(STATUS "RTOSporter：内核中断与外设中断强符号检查通过")
