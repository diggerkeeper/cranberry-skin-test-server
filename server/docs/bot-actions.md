# Action demo / 动作演示

Owner, after landing: F8 → Bots → Action demo, or /bots demo [action|stop].
The actor exists only on the requesting connection. No combat registration, threats, projectiles or rewards.
Repeat each action individually and compare it with a second player's movements.

|动作|数据包或缺口|代码出处|游戏显示|
|---|---|---|---|
|move 站走跑冲刺|PlayerUpdatePosition，四种速度|Combat/BotMovement.cs、CombatBot.cs|待确认|
|crouch 蹲|同上，Stopped + Crouching|Movement/MovementPosture.cs|待确认|
|prone 趴|未发送，速度系数不足以确定姿态位|Movement/MovementPosture.cs|待确认|
|jump 跳|位置弧线 + 姿态位 4（起跳）、5（下落）、10（落地）；客户端 140c553c5 确认|Movement/MovementPosture.cs|待确认|
|aim 瞄准|WeaponStance 2 = State_Ironsights；客户端 140c83f80 确认|Combat/CombatBot.cs|待确认|
|swap 空手再持枪|SetCharacterEquipment 移除并恢复枪槽|Combat/PracticeTargetKit.cs|待确认|
|reload 换弹|Reload / ReloadLoopEnd，武器行沿用 FireCombatBot|Combat/RemoteWeaponPackets.cs、ZoneService.Bots.cs|待确认|
|heal 绷带|MedicalEffectTag / RemoveMedicalEffect，仅标签，未找到独立动作|ZoneService.HealingHud.cs|待确认|
|throw 投掷|未发送，缺无实体、无伤害的投掷动作依据|Combat/ThrowableArm.cs|待确认|
|loot 拾取|未发送。InteractionAnimations.txt 用 Action + ActionType，但第三人称动画网络没有 ActionType|CharacterPlayAnimation.cs|待确认|
|emote 表情|Start / Stop，当前第一个表情槽|Emotes/EmotePackets.cs、EmoteLoadout.cs|待确认|
