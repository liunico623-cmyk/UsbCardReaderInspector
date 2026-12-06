using System;
using System.Text;

namespace UsbCardReaderInspector
{
    public static class ReportFormatter
    {
        public static string BuildFullTextReport(UsbTreeNode node)
        {
            if (node == null) return "未选中任何设备节点。";

            StringBuilder sb = new StringBuilder();
            sb.AppendLine("============================================================");
            sb.AppendLine("USB 读卡器主控与描述符完整报告 (UTF-8)");
            sb.AppendLine("生成时间: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
            sb.AppendLine("============================================================");
            sb.AppendLine();

            // 1. Chip Guess Summary
            sb.AppendLine("[主控芯片智能识别]");
            if (node.ChipGuess != null)
            {
                sb.AppendLine("  设备类别     : " + SafeVal(node.ChipGuess.CategoryBadge));
                sb.AppendLine("  推测主控品牌 : " + SafeVal(node.ChipGuess.BrandName));
                sb.AppendLine("  推测主控型号 : " + SafeVal(node.ChipGuess.SuspectedModel));
                sb.AppendLine("  识别依据     : " + SafeVal(node.ChipGuess.Evidence));
            }
            sb.AppendLine();

            // 2. USB Device Descriptor
            UsbDeviceDescriptorInfo d = node.Descriptor;
            sb.AppendLine("[USB 设备描述符]");
            if (d != null && d.HasDescriptor)
            {
                bool isCtrl;
                string vendorLookup = ChipDatabase.LookupVendorName(d.VidHex, out isCtrl);
                string vidLine = "0x" + d.VidHex + (string.IsNullOrEmpty(vendorLookup) ? "" : ("  (" + vendorLookup + ")"));

                sb.AppendLine("  厂商 ID (VID)         : " + vidLine);
                sb.AppendLine("  产品 ID (PID)         : 0x" + d.PidHex);
                sb.AppendLine("  设备版本号 (bcdDevice): " + d.BcdDeviceFormatted);
                sb.AppendLine("  USB 协议版本 (bcdUSB) : " + d.BcdUsbFormatted);
                sb.AppendLine("  厂商字符串 (iMfg)     : " + FormatStringDesc(d.ManufacturerIndex, d.ManufacturerString));
                sb.AppendLine("  产品名称 (iProduct)   : " + FormatStringDesc(d.ProductIndex, d.ProductString));
                sb.AppendLine("  序列号 (iSerialNumber): " + FormatStringDesc(d.SerialNumberIndex, d.SerialNumberString));
                sb.AppendLine("  连接速率 (Speed)      : " + SafeVal(d.ConnectionSpeedText));
                sb.AppendLine("  连接状态              : " + SafeVal(d.ConnectionStatusText));
                sb.AppendLine("  设备类 (bDeviceClass) : " + ChipDatabase.DescribeUsbClass(d.DeviceClass));
                sb.AppendLine(string.Format("  SubClass / Protocol   : 0x{0:X2} / 0x{1:X2}", d.DeviceSubClass, d.DeviceProtocol));
                sb.AppendLine(string.Format("  MaxPacketSize0 / Cfg  : {0} bytes / {1} 配置 (当前={2})",
                    d.MaxPacketSize0, d.NumConfigurations, d.CurrentConfigurationValue));
                if (d.MaxPowerMa > 0)
                {
                    sb.AppendLine(string.Format("  最大申请电流          : {0} mA", d.MaxPowerMa));
                }
                sb.AppendLine(string.Format("  端口号 / 设备地址     : Port {0} / Address {1} / OpenPipes {2}",
                    node.PortNumber, d.DeviceAddress, d.NumberOfOpenPipes));
            }
            else
            {
                sb.AppendLine("  节点名称 : " + SafeVal(node.DisplayName));
                sb.AppendLine("  节点类型 : " + node.Kind.ToString());
                if (node.NumberOfPorts > 0)
                {
                    sb.AppendLine("  端口数量 : " + node.NumberOfPorts);
                }
            }
            sb.AppendLine();

            // 3. SCSI INQUIRY / Storage Info
            sb.AppendLine("[SCSI INQUIRY 与大容量存储 / 读卡器槽位信息]");
            if (node.ScsiDevices != null && node.ScsiDevices.Count > 0)
            {
                for (int i = 0; i < node.ScsiDevices.Count; i++)
                {
                    ScsiInquiryInfo scsi = node.ScsiDevices[i];
                    sb.AppendLine(string.Format("  --- 逻辑存储通道 / 槽位 #{0} ---", i + 1));
                    sb.AppendLine("  查询方式        : " + SafeVal(scsi.QueryMethod));
                    sb.AppendLine("  SCSI Vendor ID  : " + SafeVal(scsi.VendorId));
                    sb.AppendLine("  SCSI Product ID : " + SafeVal(scsi.ProductId));
                    sb.AppendLine("  SCSI Revision   : " + SafeVal(scsi.ProductRevision));
                    sb.AppendLine("  SCSI Serial     : " + SafeVal(scsi.SerialNumber));
                    sb.AppendLine("  可移动介质      : " + (scsi.RemovableMedia ? "是 (Removable)" : "否 (Fixed)"));
                    sb.AppendLine("  总线类型        : " + SafeVal(scsi.BusType));
                    if (scsi.PhysicalDriveNumber >= 0)
                    {
                        sb.AppendLine(string.Format("  物理磁盘号      : PhysicalDrive{0}", scsi.PhysicalDriveNumber));
                    }
                    sb.AppendLine("  盘符 / 介质状态 : " + SafeVal(scsi.DriveLetters));

                    StorageHealthAndCapacityInfo hc = scsi.HealthAndCapacity;
                    if (hc != null)
                    {
                        sb.AppendLine("  介质在位        : " + (hc.MediaPresent ? "已插卡 / 有存储介质" : "未插卡 (空槽位)"));
                        if (hc.MediaPresent)
                        {
                            if (hc.PartitionTotalBytes > 0)
                            {
                                sb.AppendLine(string.Format("  分区容量 / 剩余 : 总计 {0} | 已用 {1} ({2:0.#}%) | 剩余 {3}",
                                    ChipDatabase.FormatBytes(hc.PartitionTotalBytes),
                                    ChipDatabase.FormatBytes(hc.UsedBytes),
                                    hc.UsedPercent,
                                    ChipDatabase.FormatBytes(hc.FreeBytes)));
                                sb.AppendLine(string.Format("  卷标 / 文件系统 : {0} | {1}", SafeVal(hc.VolumeLabel), SafeVal(hc.FileSystem)));
                            }
                            if (hc.PhysicalBytes > 0)
                            {
                                sb.AppendLine(string.Format("  物理原始容量    : {0} ({1:N0} 字节, {2})",
                                    ChipDatabase.FormatBytes(hc.PhysicalBytes),
                                    hc.PhysicalBytes,
                                    SafeVal(hc.NominalCapacityHint)));
                            }
                        }
                        sb.AppendLine("  健康度 (SMART)  : " + SafeVal(hc.HealthSummary));
                        if (hc.TemperatureC > -100 || hc.PowerOnHours >= 0 || hc.ReallocatedSectors >= 0)
                        {
                            sb.AppendLine(string.Format("  SMART 指标      : 温度={0} | 通电={1} | 通电次数={2} | 重映射扇区={3} | 待映射={4}",
                                hc.TemperatureC > -100 ? (hc.TemperatureC + "°C") : "-",
                                hc.PowerOnHours >= 0 ? (hc.PowerOnHours + " 小时") : "-",
                                hc.PowerCycleCount >= 0 ? (hc.PowerCycleCount + " 次") : "-",
                                hc.ReallocatedSectors >= 0 ? hc.ReallocatedSectors.ToString() : "-",
                                hc.PendingSectors >= 0 ? hc.PendingSectors.ToString() : "-"));
                        }
                        if (!string.IsNullOrEmpty(hc.HealthSourceNote))
                        {
                            sb.AppendLine("  健康度说明      : " + hc.HealthSourceNote);
                        }
                        sb.AppendLine("  闪存颗粒 / 介质 : " + SafeVal(hc.FlashSummary));
                        if (!string.IsNullOrEmpty(hc.FlashDetailNote))
                        {
                            sb.AppendLine("  颗粒识别说明    : " + hc.FlashDetailNote);
                        }
                    }

                    if (!string.IsNullOrEmpty(scsi.UsbstorVen) || !string.IsNullOrEmpty(scsi.UsbstorProd))
                    {
                        sb.AppendLine(string.Format("  USBSTOR PnP 标识: VEN={0} | PROD={1} | REV={2}",
                            SafeVal(scsi.UsbstorVen), SafeVal(scsi.UsbstorProd), SafeVal(scsi.UsbstorRev)));
                    }
                    if (!string.IsNullOrEmpty(scsi.PnpInstanceId))
                    {
                        sb.AppendLine("  磁盘实例 ID     : " + scsi.PnpInstanceId);
                    }
                    if (!string.IsNullOrEmpty(scsi.RawInquiryAscii))
                    {
                        sb.AppendLine("  Raw INQUIRY ASC : " + scsi.RawInquiryAscii);
                    }
                    if (!string.IsNullOrEmpty(scsi.RawInquiryHex))
                    {
                        sb.AppendLine("  Raw INQUIRY HEX :");
                        sb.AppendLine("    " + scsi.RawInquiryHex.Replace("\r\n", "\r\n    "));
                    }
                    if (!string.IsNullOrEmpty(scsi.ErrorMessage))
                    {
                        sb.AppendLine("  提示信息        : " + scsi.ErrorMessage);
                    }
                }
            }
            else
            {
                sb.AppendLine("  未检测到关联的 USBSTOR / SCSI 磁盘通道（非存储设备或未加载存储驱动）。");
            }
            sb.AppendLine();

            // 4. Interfaces
            if (d != null && d.Interfaces != null && d.Interfaces.Count > 0)
            {
                sb.AppendLine("[USB 接口与端点描述符]");
                foreach (UsbInterfaceInfo iface in d.Interfaces)
                {
                    string transport = string.IsNullOrEmpty(iface.TransportDescription) ? "" : (" [" + iface.TransportDescription + "]");
                    sb.AppendLine(string.Format("  Interface #{0} (Alt {1}): Class={2}, SubClass=0x{3:X2}, Protocol=0x{4:X2}{5}",
                        iface.InterfaceNumber,
                        iface.AlternateSetting,
                        ChipDatabase.DescribeUsbClass(iface.InterfaceClass),
                        iface.InterfaceSubClass,
                        iface.InterfaceProtocol,
                        transport));

                    foreach (UsbEndpointInfo ep in iface.Endpoints)
                    {
                        sb.AppendLine(string.Format("    - Endpoint 0x{0:X2} ({1}, {2}), MaxPacket={3}, Interval={4}",
                            ep.EndpointAddress, ep.Direction, ep.TransferType, ep.MaxPacketSize, ep.Interval));
                    }
                }
                sb.AppendLine();
            }

            // 5. Windows PnP Details
            sb.AppendLine("[Windows PnP 与驱动信息]");
            sb.AppendLine("  DeviceInstanceId : " + SafeVal(node.PnpInstanceId));
            sb.AppendLine("  DriverKeyName    : " + SafeVal(node.DriverKeyName));
            sb.AppendLine("  FriendlyName     : " + SafeVal(node.PnpFriendlyName));
            sb.AppendLine("  DeviceDesc       : " + SafeVal(node.PnpDeviceDesc));
            sb.AppendLine("  Service          : " + SafeVal(node.PnpService));
            sb.AppendLine("  Location         : " + SafeVal(node.PnpLocation));
            if (!string.IsNullOrEmpty(node.AccessWarning))
            {
                sb.AppendLine("  访问提示         : " + node.AccessWarning);
            }

            return sb.ToString();
        }

        private static string FormatStringDesc(byte index, string value)
        {
            if (index == 0) return "(无 / Index=0)";
            if (string.IsNullOrEmpty(value)) return string.Format("(Index={0}, 未读取到内容)", index);
            return string.Format("{0}  (Index={1})", value, index);
        }

        private static string SafeVal(string s)
        {
            return string.IsNullOrEmpty(s) ? "-" : s;
        }
    }
}
