# 小强 iPhone 电子宠物

这是 Windows 小强桌宠的 iPhone 版本源码。iOS 不允许应用长期悬浮在其他 App 上方，因此本项目采用主应用、桌面组件和 Live Activity 的组合形态。

## 已包含

- SwiftUI 主应用与 SpriteKit 宠物房间
- 两套皮肤及预加载纹理图集
- 摸头、拖动、喂食、呼唤、睡觉、唱歌和自动行为
- 名字、习惯、爱好、性格、心情、饥饿、精力和亲密度
- DeepSeek 对话及 Keychain 密钥保存
- 无固定时长上限的 iOS 原生语音识别与语音播报
- 小、中尺寸桌面组件与快捷喂食
- 锁屏 Live Activity 和灵动岛状态

## 在 Mac 上打开

1. 安装最新版 Xcode 和 XcodeGen。
2. 在本目录运行 `xcodegen generate`。
3. 打开生成的 `XiaoQiangPetIOS.xcodeproj`。
4. 在两个 Target 中选择同一个开发团队。
5. 将 `group.com.xiaoqiang.pet` App Group 注册到自己的 Apple Developer 账号；若 Bundle ID 已占用，同时修改 `project.yml` 和两个 entitlements 文件。
6. 选择真机运行。语音识别、麦克风、Live Activity 和组件共享数据应以真机结果为准。

在 Windows 或 Mac 上可先运行 `./scripts/validate-assets.ps1`，检查纹理尺寸、资源数量、图标、声音以及 plist/JSON 格式。

## 发布说明

当前 DeepSeek 直连方式只适合个人测试，密钥保存在本机 Keychain。面向 App Store 发布前，应改为自有服务端代理并加入鉴权、额度限制、隐私政策和数据删除说明。

本项目在 Windows 环境生成，尚未经过 Xcode 编译和苹果真机签名；`project.yml`、Swift 源码和资源清单已按 iOS 17 工程组织。
