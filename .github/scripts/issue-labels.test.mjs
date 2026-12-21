import assert from 'node:assert/strict';
import test from 'node:test';
import { suggestLabels } from './issue-labels.mjs';

const cases = [
  ['JDK 镜像下载失败', null, [], ['bug', 'area:download', 'area:toolchain']],
  ['希望支持导出配置', '', [], ['feat', 'area:config']],
  ['优化窗口布局', '', [], ['enhancement', 'area:ui']],
  ['How do I restore my backup?', 'Gradle error', [], ['question', 'area:toolchain', 'area:config']],
  ['[Bug] 如何解决升级失败', 'MSI', [], ['bug', 'area:update']],
  ['反馈', 'Update.json download failed', [], ['bug', 'area:download', 'area:update']],
  ['[Feat] 新增按钮', '### 配置\n\n```\nNDK error\n```', ['question', 'help wanted'], ['area:ui']],
  ['README 拼写', '', [], ['documentation']],
  ['其他反馈', null, [], []],
];

for (const [title, body, names, expected] of cases) {
  test(title, () => {
    const labels = names.map(name => ({ name }));
    assert.deepEqual(suggestLabels({ title, body, labels }), expected);
    labels.push(...expected.map(name => ({ name })));
    assert.deepEqual(suggestLabels({ title, body, labels }), []);
  });
}
