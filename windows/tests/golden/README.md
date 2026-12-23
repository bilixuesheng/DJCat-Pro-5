# 标准答案

这里的 JSON 由 Pro 5 的 Python 代码生成，Pro 6 的 C# 代码在测试里和它们逐条对照。Pro 5 改了规则，或要多对几种情况，就改对应的 `generate_*.py`，在仓库根目录重新生成：

```bash
uv run --frozen python windows/tests/golden/generate_settings.py
```

转正之后 Pro 5 的代码会删掉，那时这些文件就成了固定的样例，脚本一并删。
