import re

from markdown_it import MarkdownIt
from markdown_it.tree import SyntaxTreeNode

# 本机图片路径常带空格（「作业 1.png」）或「复制为路径」留下的双引号，照 CommonMark 都不算
# 图片。解析前把这类盘符路径包进 <>，见 docs/adr/0015。
_LOCAL_IMAGE_RE = re.compile(
    r'(!\[[^\]\n]*\]\()\s*"?((?:file:///)?[A-Za-z]:[\\/][^\n<>"]*?'
    r'\.(?:png|jpe?g|gif|bmp|webp|ico|svg|tiff?))"?\s*\)',
    re.IGNORECASE,
)


class MarkdownService:
    def __init__(self):
        # html=False: raw HTML is rendered as escaped text, never interpreted.
        self._md = MarkdownIt("commonmark", {"html": False, "linkify": True})
        self._md.enable(["table", "strikethrough", "linkify"])
        defaultValidate = self._md.validateLink
        # file:///C:/… 的本机图片也要认；读哪些地址由 ImagePlaceholder 决定，链接只打开 http(s)。
        self._md.validateLink = lambda url: (
            url.strip().lower().startswith("file:") or defaultValidate(url)
        )

    def toTree(self, text: str) -> SyntaxTreeNode:
        return SyntaxTreeNode(self._md.parse(_LOCAL_IMAGE_RE.sub(r"\1<\2>)", text)))


markdownService = MarkdownService()
