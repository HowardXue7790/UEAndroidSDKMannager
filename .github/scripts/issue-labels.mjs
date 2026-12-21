const types = [
  ['documentation', /文档|教程|\b(?:docs?|documentation|readme)\b/i],
  ['feat', /新增|增加|新功能|希望支持|建议支持|\b(?:feat|feature request|add support)\b/i],
  ['enhancement', /优化|改进|改善|\b(?:enhancement|improve|optimize)\b/i],
  ['question', /如何|怎么|请问|能否|\b(?:question|how (?:do|can|to)|why)\b/i],
  ['bug', /崩溃|闪退|失败|报错|异常|卡死|无法|不生效|\b(?:bug|crash(?:es|ed)?|error|fail(?:s|ed|ure)?|not working)\b/i],
];

const areas = [
  ['area:download', /下载|镜像|续传|校验|\b(?:downloads?|mirrors?|checksum|sha-?256)\b/i],
  ['area:toolchain', /工具链|组件库|\b(?:sdk|ndk|jdk|java|cmake|gradle|adb|build[ -]tools|toolchain)\b/i],
  ['area:config', /配置|备份|还原|写保护|识别引擎|引擎识别|\.ini\b|\b(?:config(?:uration)?|backup|restore|autosdk)\b/i],
  ['area:update', /安装包|自动更新|检查更新|程序更新|管理器更新|更新窗口|版本升级|升级失败|\b(?:msi|installer|updater|update\.json|auto[ -]?update)\b/i],
  ['area:ui', /界面|窗口|按钮|弹窗|布局|缩放|显示不全|\b(?:ui|layout|dialog|button|dpi)\b/i],
];

export function suggestLabels({ title, body, labels }) {
  const existing = new Set(labels.map(label => label.name.toLowerCase()));
  // Ignore form headings and fenced logs when matching keywords.
  const details = (body ?? '').replace(/^```[^]*?^```.*$/gm, '').replace(/^### .*$/gm, '');
  const text = title + '\n' + details;
  const additions = [];
  if (!types.some(([name]) => existing.has(name))) {
    const prefix = /^\[(bug|feat|enhancement|question|documentation)\]/i.exec(title);
    const match = input => types.find(([, pattern]) => pattern.test(input))?.[0];
    const type = prefix?.[1].toLowerCase() ?? match(title) ?? match(details);
    if (type) additions.push(type);
  }
  for (const [name, pattern] of areas) {
    if (!existing.has(name) && pattern.test(text)) additions.push(name);
  }
  return additions;
}
