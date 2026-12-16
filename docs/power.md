# WattView 的功耗读数和估算

主数字是 Windows RAPL CPU 封装功率和 NVIDIA 显卡整板功率之和。每秒刷新，曲线与下方最低、平均、最高都取最近 60 秒的有效样本。显卡温度来自显卡驱动，CPU 温度只在 HWiNFO 提供最新的共享内存读数时显示。横线表示暂时无数据。

从 1.2 版开始，展开模式的 CPU 一行和极简模式右侧每秒显示一次 CPU 总体频率（GHz）。读数来自 Windows 性能计数器 `\Processor Information(_Total)\Actual Frequency`，表示系统测得的处理器汇总值，单个核心的瞬时频率可能更高或更低。计数器不可用时显示「— GHz」并自动重试。频率仅供查看，不参与功耗和电费计算。

整机估算功率 =（CPU + GPU + 其他硬件功率）÷ 电源效率。其他硬件包括主板、内存、硬盘、风扇、由主机供电的外设和未被计入的供电损耗。不包含单独接电的显示器等设备。当前版本没有接入插座功率计。

## 其他硬件估算

主界面的「其他硬件」一行包括下列三部分。鼠标悬停看各盘活动与估算，单击进入设置。默认采用自动估算，升级时若旧版已自定义 35 W 以外的数值则沿用固定模式。取消自动估算即可手动设置其他硬件总功率。

| 部分 | 初始假设 | 依据和局限 |
|---|---|---|
| 主板、散热、灯光、USB 与主板供电损耗等 | 24 W | 合并预留，约 15 W 给主板与供电损耗、9 W 给散热和其他外设。没有逐件瓦数传感器。作为量级参考，[PROM21 芯片](https://www.tomshardware.com/news/amds-multi-chiplet-x670-x670e-strategy)最大额定 7 W，[一款 120 mm 风扇](https://www.noctua.at/en/products/nf-a12x25-pwm/specifications)典型 1.2 W。不能凭此反推出本机实际功率。 |
| 两条 16 GB DDR5-6000 | 6 W | 暂按每条 3 W 粗估。内存高频访问可能增加功耗，[Micron 表 2](https://tw.micron.com/content/dam/micron/global/public/documents/products/product-flyer/lpddr5x-camm2-technical-brief.pdf#page=4)展示了另一款 DDR5 在不同状态下的电流差异。该估算没有使用内存功率和实际带宽读数，不能用已分配的容量代替。 |
| 三块 SSD | 合计约 1.5–17.3 W | 根据每秒物理磁盘活动插值，表中上限对应三盘同时按各自读取参数满负载的模型值。 |

SSD 参考参数均取自对应容量的产品文档。两款三星用活跃平均功率，西数用持续顺序操作平均最大功率。厂商测试负载不同。

| 盘 | 读 W | 写 W |
|---|---:|---:|
| [Samsung 9100 PRO 1TB](https://download.semiconductor.samsung.com/resources/data-sheet/Samsung_NVMe_SSD_9100_PRO_Datasheet_Rev.2.0_10149814992944.pdf#page=3) | 7.6 | 7.2 |
| [Samsung 980 PRO with Heatsink 1TB](https://download.semiconductor.samsung.com/resources/data-sheet/samsung_nvme_ssd_980_pro_with_heatsink_datasheet_rev_2.0.pdf#page=3) | 6.2 | 5.7 |
| [WD PC SN530 1TB](https://downloads.sandisk.com/downloads/um/pcsn530-pm.pdf#page=18) | 3.5 | 2.9 |

每盘估算 = 空闲预留 × 空闲时间比例 + 读写加权功率 × 忙碌时间比例。按操作系统每秒读写字节占比分配读写权重。每盘空闲先预留 0.5 W，这是桌面环境的估算假设。Windows 的空闲比例无法确定 NVMe 实际处于哪种节能状态，低功耗待机可能远低于该数值。随机访问、写缓存和后台回收也会造成误差。

三块盘按型号和物理编号匹配。缺少任一块的读数、启动预热和旧版无磁盘记录的时段，用原来的固定总额（默认 35 W）代替以上三部分，不重复叠加。1.1.1 版在下一秒重试异常读数，连续三次失败才重新匹配硬盘。CSV 增加 SSD 有效时长和估算均值。小窗不会读取硬盘中的用户文件来判断负载。

## 电源效率和电费

初始电源效率为 90%，不会随负载自动改变。例如，ROG Strix 1200W Platinum 在约 115 V 市电下、约 150 W 直流输出时，按 [80 PLUS](https://www.clearesult.com/80plus/sites/80plus/files/manufacturer-certificate/ASUS_ROG-STRIX-1200P-GAMING_1200W_SOCE%207345_Report.pdf) 与 [Cybenetics](https://www.cybenetics.com/evaluations/psus/2564/) 相邻负载点分别线性插值，得到约 90.7% 与 91.2%。这一负载下可参考 91%。

如有插座功率计，单独计量主机。在平稳负载下，对齐同一分钟的插座均值和小窗合计均值。其他硬件功率约等于插座平均瓦数 × 效率小数 − 小窗合计平均瓦数。自动模式下再减去内存和 SSD 估算才能得到主板等项目的预留功率。重复几次取典型值。仅凭插座功率及 CPU、GPU 合计无法同时独立确定效率和其他硬件功率。

电价按美元 / kWh 计。可以在设置里输入自己的单价，留空时只统计用电量。小窗使用一个固定电价估算，不自动分时、分阶梯或加入固定月费。更改参数会重算对应时段的估算值，保留原始 CPU 与显卡合计的能量和监测时长。

## 统计和隐私

仅在程序运行且两个功率通道都有有效读数时累计，超过 3 秒的空档、休眠和退出期间不补算。按当地日期分天。正常和假睡眠对比使用当月两组有效时段的平均合计功率。程序读取同项目「假睡眠」的恢复记录并核对活动标记，包含其各模式与预览。状态不明和状态切换的间隔不计入两组对比。负载不同也会导致均值差异。

设置和每日汇总保存在 `%LOCALAPPDATA%\WattView` 的 settings.json 与 usage.json。约每 30 秒和正常退出时写入用电记录，.bak 保留上一版。最近一分钟的曲线只保留在内存中。无网络上传。
