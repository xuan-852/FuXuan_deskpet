# 离线依赖与许可清单（RD02）

## 运行时依赖

| 组件 | 版本 | 许可 | 来源 | 放置位置 |
|---|---|---|---|---|
| `pdfjs-dist`（PDF.js generic build） | `6.5.438` | Apache-2.0 | npm registry tarball `https://registry.npmjs.org/pdfjs-dist/-/pdfjs-dist-6.5.438.tgz`（integrity `sha512-vg8Pw1x+AFKy4AMDvhuWl5cOYV8d698UoEANoFFhc79hqXDnZQqnOXoxw3HG907WHOg1JYOvLhP756boddFxpA==`，shasum `e7f8986ec4ea04057b5d9d2f0e5b63ea94d2303f`） | `vendor/pdfjs/` |

仅复制离线运行所需文件，未复制 source map / legacy 构建：

- `vendor/pdfjs/build/pdf.min.mjs`（sha256 `3a88402882cfa3e7e72c2c9b5149f52f0f88baf1c5b62aa11a41abdbc2072440`）
- `vendor/pdfjs/build/pdf.worker.min.mjs`（sha256 `1e64c8240e54735ec5913b37acd5134747799cb8c6bb3777c70adbc01232d2aa`）
- `vendor/pdfjs/cmaps/`（PDF.js CMap 资源，含 `LICENSE`）
- `vendor/pdfjs/standard_fonts/`（Liberation / Foxit 标准字体与 `LICENSE_FOXIT`、`LICENSE_LIBERATION`）
- `vendor/pdfjs/wasm/`（JBIG2 / OpenJPEG / QCMS / QuickJS wasm 与各自 LICENSE 文件）
- `vendor/pdfjs/iccs/`（ICC profile 与 `LICENSE`）
- `vendor/pdfjs/LICENSE`（PDF.js 主许可 Apache-2.0）

合计 205 个文件，约 4.89 MiB（5,125,670 字节）。全部通过相对 `import.meta.url` 同源加载，无 CDN、无外网回源。

仓库根 `.gitignore` 的 `[Bb]uild/` 会忽略 `vendor/pdfjs/build/`。本目录的 `.gitignore` 仅对该子目录及其两个 `.mjs` 做例外，确保 `pdf.min.mjs` 与 `pdf.worker.min.mjs` 随 Git 提交交付，干净检出无需另行下载或借用缓存。两份文件的 SHA-256 与上级清单及 `pdfjs-dist@6.5.438` tarball（SHA-1 `e7f8986ec4ea04057b5d9d2f0e5b63ea94d2303f`，SHA-256 `7461aefcd27c4ef0dd76f9ca5760f09466eb6b3f934432670c12132e7b3d6faa`）一致；`vendor/pdfjs/LICENSE` 与 tarball 内 `LICENSE` 逐字节一致。

### 随包第三方许可文件

- `vendor/pdfjs/LICENSE` — Apache License 2.0（PDF.js）
- `vendor/pdfjs/cmaps/LICENSE`
- `vendor/pdfjs/standard_fonts/LICENSE_FOXIT`、`LICENSE_LIBERATION`
- `vendor/pdfjs/wasm/LICENSE_JBIG2`、`LICENSE_OPENJPEG`、`LICENSE_PDFJS_JBIG2`、`LICENSE_PDFJS_OPENJPEG`、`LICENSE_PDFJS_QCMS`、`LICENSE_PDFJS_QUICKJS`、`LICENSE_QCMS`、`LICENSE_QUICKJS`
- `vendor/pdfjs/iccs/LICENSE`

## 开发/自测期依赖（不随运行时加载）

| 组件 | 本机验证版本 | 用途 | 许可 |
|---|---|---|---|
| Node.js | 24.16.0 | 运行 `selftest/run-browser-test.mjs`（使用内置 `http`/`WebSocket`，无 npm 依赖） | MIT |
| Microsoft Edge（Chromium） | 本机安装版（CDP headless） | 可复核浏览器测试 | 专有（仅作为测试宿主，不随包分发） |
| Python | 3.13.14 | 仅在重新生成样例 PDF 时使用 `make_fixtures.py` | PSF |
| reportlab | 5.0.1 | 生成自写样例/扫描件 PDF（仅开发期） | BSD |
| pypdf | 6.15.0 | 生成加密异常样本（仅开发期） | BSD-3-Clause |
| Pillow | 12.3.0 | 生成扫描件占位图（仅开发期） | MIT-CMU |

样例 PDF 为本次自写占位内容，已提交在 `selftest/fixtures/`，正常测试无需重新生成或安装上述 Python 包。
