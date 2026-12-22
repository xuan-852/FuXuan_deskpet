# RD02 自测样例（全部为自写占位内容）

由 `make_fixtures.py` 生成（开发期依赖见 `DEPENDENCIES.md`），提交的是生成结果：

| 文件 | 用途 | 预期结果（浏览器实测） |
|---|---|---|
| `sample-text.pdf` | 2 页，中文 CID 字体 + 英文，两页各含一次重复句 `The quick brown fox jumps over the lazy dog.` | 打开成功，`pageCount=2`；第 1 页 `pageRoot.textContent` 含中文与英文；真实鼠标拖选得到该句；`start=31,end=75` 切片一致；第 2 页切换成功且旧 canvas 释放为 `0×0` |
| `other-book.pdf` | 1 页另一份资料 | 换书后 `docId` 变化、旧阅读区移除、新文本可读 |
| `encrypted.pdf` | 由 `sample-text.pdf` 用用户密码 `rd02-secret` 加密 | `openPdf` 拒绝：`PASSWORD_REQUIRED`，不创建阅读区；消息含「受密码保护」 |
| `corrupt.pdf` | 头部声明 PDF 1.7 但主体损坏 | `openPdf` 拒绝：`INVALID_PDF`，不创建阅读区；消息含「已损坏或不是有效的 PDF」 |
| `scanned-no-text.pdf` | 单页纯图片（无文字层） | `openPdf` 拒绝：`NO_TEXT_LAYER`，不创建阅读区；消息含「扫描件」「文字层」 |
