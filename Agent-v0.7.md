# 小强 AI Agent v0.7 - 布偶猫皮肤

## 本版新增

- 新增经典海豹双色布偶猫皮肤，可在设置或右键菜单中切换。
- 提供 77 帧透明动画：待机眨眼、走路、摸头、抱起、落地、进食、舔毛、睡觉、观察、玩耍、伸展和唱歌。
- 新增布偶猫专属离线相册：窗边暖阳、雨夜留灯和屋顶朋友。
- 皮肤切换后继续沿用本地设置持久化，重启后保持选择。

## 动画策略

- 所有帧统一为 256×256 RGBA，并按动作统一角色尺度与脚底线。
- 皮肤载入时一次性解码并冻结图片，动画循环只切换内存帧。
- 不使用跨轮廓淡入淡出，避免走动和表情切换出现重影。

## 素材位置

- 角色设定稿：`assets/skins/ragdoll/design/ragdoll-character-sheet-v1.png`
- 动作生成源图：`assets/skins/ragdoll/sheets/`
- 程序动画帧：`src/XiaoQiangPet/Assets/Skins/Ragdoll/`
- 相册图片：`src/XiaoQiangPet/Assets/Gallery/ragdoll-*.png`
- 生成记录：`assets/skins/ragdoll/imagegen-prompts.md`

## 验证

- 项目 Release 构建通过。
- 布偶猫皮肤专项冒烟测试验证 77 帧的尺寸、透明通道、可见内容、状态覆盖和相册匹配。
- 原 Agent 功能 43 项离线冒烟测试通过。
