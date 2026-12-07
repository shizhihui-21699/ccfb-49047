#!/usr/bin/env bash
# 构建解决方案并运行内置演示航次（中文理算报告输出到终端）。
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

echo "==> 构建 GeneralAverage.sln"
dotnet build GeneralAverage.sln -v q

echo "==> 运行演示航次（海澜号：抛货 + 宁波舟山港避难 11 天）"
dotnet run --project src/GeneralAverage.Cli --no-build -- demo "$@"
