# 蓝白母猫 ImageGen 提示词

生成方式：Codex 内置 `imagegen`。

## 输入图角色

- 小强三张照片：英短圆脸、小耳朵、厚实体型、粗尾巴、金色眼睛和严肃神态参考。
- `blue-white-female-character-sheet-v1.png`：后续动画唯一角色母版。
- 已确认动作母表：只用于锁定绘制质感、角色尺寸与动作节奏。

## 角色母版

```text
Use case: stylized-concept
Asset type: production character model sheet for a Windows desktop pet skin and later frame-by-frame animation
Primary request: Design a complete original chibi British Shorthair female cat, the blue-and-white female companion skin for XiaoQiang.
Subject: One consistent blue-and-white female British Shorthair. Blue-gray cap, ears, back and thick tail; symmetrical white inverted-V forehead blaze, white muzzle, cheeks, chin, chest, belly, lower legs and paws; round face, small ears, short legs, amber-gold eyes. Gentler than XiaoQiang but still mildly serious. No clothes, accessories, eyelashes, makeup, human hair or human anatomy.
Character identity lock: same face width, ear placement, eye spacing, muzzle shape, body length, leg length, tail thickness and coat markings in every view and expression.
Layout: landscape character sheet; front, exact left side and exact back full-body views on a shared baseline; six expression heads; nine unlabeled color swatches.
Style: premium hand-drawn digital illustration, soft graphite and colored-pencil texture, clean silhouette, subtle short plush fur, simplified chibi realism.
Constraints: exactly one identity, three turnaround views and six expression heads; no text, logo, watermark, cropped paws or overlapping figures.
```

## 动画公共约束

```text
Asset type: frame-by-frame animation sprite sheet for a Windows desktop pet.
Use the approved character sheet as the absolute identity reference. Preserve the exact round face, small ears, amber eyes, symmetric white blaze, blue-gray cap/back/tail and white chest/belly/lower legs/paws.
Keep identical scale, camera, baseline, proportions, markings, lighting and line weight across frames. Use small incremental pose changes and a seamless loop.
One complete cat per cell with safe empty padding. No text, border, watermark, shadow, motion blur, ghosting, extra limbs, crop, overlap or identity drift.
```

## 动作清单

- 待机与自然眨眼：8 帧，呼吸、三段闭眼、睁眼与轻微耳动。
- 自然走路：8 帧，接触、下沉、经过、抬升及反相四阶段；最终采用 `4×2` 网格补画。
- 摸头与求关注：6 帧，抬头、软化眼神、闭眼笑、向前贴近并复位。
- 被拖起与弹性落地：8 帧，悬空 3 帧、释放、接触、压缩、回弹与坐稳；最终采用 `4×2` 网格补画。
- 进食：7 帧，发现食盆、低头、咀嚼、舔嘴和满足抬头。
- 舔毛：8 帧，抬爪、舔爪、擦脸、擦耳并复位。
- 睡觉与呼吸：6 帧，闭眼、落头、腹部呼吸和轻微耳尾动作。
- 观察：4 帧，耳朵转向、抬头追踪并复位。
- 玩耍扑跳：8 帧，警觉、压低、蓄力、推进、低跳、落地、压缩和复位；最终采用 `4×2` 网格补画。
- 伸懒腰：6 帧，前爪前伸、胸口下压、臀部抬高并复位。
- 唱歌与说话：8 帧，小幅口型、头部节奏、闭眼延音和复位，不绘制音符或麦克风。

## 网格补画规则

```text
Layout: exactly 8 complete poses in a strict 4-column by 2-row grid, read left-to-right across the top row and then the bottom row. Keep at least 12 percent empty padding on every side. No pose may touch or cross a cell edge. Use a uniform pure white background when true transparency is unavailable.
```

生成后的浅色背景由 `work/process_blue_white_skin.py` 按边缘连通区域去除，再按主体空白谷值切分、统一脚底基线并输出 `256×256 RGBA PNG`。
