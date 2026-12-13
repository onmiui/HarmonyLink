# 下一步：把接收/完成卡改成主面板内浮层
目标：不再创建任何新窗口，消除抢焦点/闪帧/任务栏图标/不绘制。
步骤：
1. MainWindow 增加 overlay Grid（覆盖 mainView），内含卡片 Border；
2. ShowReceiveOverlay(sender,count,total) 返回 Task<bool>，按钮 接收/拒绝 决定结果；
3. ShowDoneOverlay(count,folder) 带 6s 自动关闭；
4. OnEvent 的 asked/stored 改调浮层，删除 ReceiveWindow/DoneWindow 使用；
5. 删除 SetForegroundWindow/FocusRetry 残留；
6. 每次改源码前先备份（本次已生成 MainWindow.cs.<timestamp>.bak）。
已回退到 out102（卡片可见的最后一个版本）。
