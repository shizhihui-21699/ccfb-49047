#!/usr/bin/env bash
# 构建并运行全部 xUnit 测试（46 个用例：分类规则、佣金利息、基数加回、迭代求解、端到端、JSON 契约）。
set -euo pipefail
cd "$(dirname "${BASH_SOURCE[0]}")/.."

dotnet test GeneralAverage.sln "$@"
