using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace UsbCardReaderInspector
{
    public static class ChipDatabase
    {
        // Card Reader & Storage Controller VID Dictionary (uppercase 4-hex VID -> Display Brand)
        private static readonly Dictionary<string, string> CardReaderVendorMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "058F", "台湾安国 Alcor Micro" },
            { "05E3", "台湾创惟 Genesys Logic" },
            { "0BDA", "瑞昱 Realtek" },
            { "14CD", "超科 Super Top" },
            { "090C", "慧荣 Silicon Motion (SMI)" },
            { "152D", "智微 JMicron" },
            { "174C", "祥硕 ASMedia" },
            { "2109", "威锋 VIA Labs" },
            { "13FE", "群联 Phison" },
            { "1E3D", "芯邦 Chipsbank" },
            { "048D", "联阳 ITE Tech" },
            { "0424", "微芯 Microchip / SMSC" },
            { "1F75", "银灿 Innostor" },
            { "0781", "闪迪 SanDisk / Western Digital" },
            { "05DC", "雷克沙 Lexar" },
            { "0951", "金士顿 Kingston" },
            { "13FD", "Initio 晶豪桥接" },
            { "0C76", "鑫创 Solid State System (3S)" },
            { "04E8", "三星 Samsung" },
            { "054C", "索尼 Sony" },
            { "1058", "西部数据 Western Digital" },
            { "0BC2", "希捷 Seagate" },
            { "045B", "瑞萨 Renesas" },
            { "1B21", "祥硕 ASMedia" },
            { "1A40", "汤铭 Terminus Technology" },
            { "2537", "诺瑞斯 Norelsys" },
            { "0930", "东芝 Toshiba / Kioxia" },
            { "0DD8", "朗科 Netac" },
            { "346D", "一芯 FirstChip" },
            { "125F", "威刚 ADATA" },
            { "090A", "联芸 / 储控芯片厂商" },
            { "21C4", "雷克沙 Lexar" },
            { "25A7", "川宇 / 通用读卡器方案" }
        };

        // General USB Vendors (for non-reader peripherals so topology looks rich like USBTreeView)
        private static readonly Dictionary<string, string> GeneralVendorMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "8086", "Intel 英特尔" },
            { "8087", "Intel 英特尔" },
            { "1022", "AMD 超威半导体" },
            { "046D", "Logitech 罗技" },
            { "045E", "Microsoft 微软" },
            { "05AC", "Apple 苹果" },
            { "04F2", "Chicony 群光电子" },
            { "13D3", "IMC Networks / AzureWave" },
            { "04CA", "Lite-On 光宝" },
            { "17EF", "Lenovo 联想" },
            { "413C", "Dell 戴尔" },
            { "03F0", "HP 惠普" },
            { "0B05", "ASUS 华硕" },
            { "1532", "Razer 雷蛇" },
            { "1B1C", "Corsair 海盗船" },
            { "1A86", "QinHeng 南京沁恒 (CH34x)" },
            { "10C4", "Silicon Labs 芯科 (CP210x)" },
            { "0403", "FTDI" },
            { "067B", "Prolific 旺玖 (PL2303)" },
            { "0409", "NEC / Renesas" },
            { "0451", "Texas Instruments 德州仪器" },
            { "2341", "Arduino" },
            { "2E8A", "Raspberry Pi" },
            { "18D1", "Google" },
            { "2717", "Xiaomi 小米" },
            { "12D1", "Huawei 华为" },
            { "2B0E", "UGREEN 绿联" },
            { "291A", "Anker 安克" },
            { "0C45", "Sonix / Microdia 松翰科技" },
            { "1EA7", "SHARKOON / 无线外设芯片" }
        };

        // Known VID:PID -> Suspected Controller Chip Model
        private static readonly Dictionary<string, string> KnownVidPidModels = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            // Alcor Micro (058F)
            { "058F:6362", "AU6362 / AU6371 多合一读卡器主控" },
            { "058F:6364", "AU6477 / AU6364 读卡器主控" },
            { "058F:6366", "AU6438 / AU6366 高速 SD/TF 读卡器主控" },
            { "058F:6387", "AU698x / AU6438 USB 2.0 闪存/读卡器主控" },
            { "058F:8468", "AU8468 USB 3.0 读卡器主控" },
            { "058F:6361", "AU6361 多合一读卡器主控" },
            { "058F:6335", "AU6335 SD/MMC 读卡器主控" },
            { "058F:6377", "AU6377 读卡器主控" },

            // Genesys Logic (05E3)
            { "05E3:0718", "GL811E / GL827 读卡器/桥接主控" },
            { "05E3:0723", "GL823 / GL827 USB 2.0 读卡器主控" },
            { "05E3:0726", "GL826 USB 2.0 读卡器主控" },
            { "05E3:0727", "GL823 / GL827L USB 2.0 TF/SD 读卡器主控" },
            { "05E3:0732", "GL3220 USB 3.0 多合一读卡器主控" },
            { "05E3:0735", "GL3221 USB 3.0 读卡器主控" },
            { "05E3:0736", "GL3223 USB 3.0 读卡器主控" },
            { "05E3:0745", "GL3224 USB 3.0 双槽读卡器主控" },
            { "05E3:0748", "GL3232 USB 3.1 Gen1 / UHS-II 读卡器主控" },
            { "05E3:0749", "GL3224 / GL3226 USB 3.0 读卡器主控" },
            { "05E3:0751", "GL3224 / GL3232S USB 3.0 读卡器主控" },
            { "05E3:0752", "GL3227 USB 3.0 SD/TF 读卡器主控" },
            { "05E3:0761", "GL3231S USB 3.2 Gen1 UHS-II 读卡器主控" },
            { "05E3:0764", "GL3232S USB 3.2 Gen1 UHS-II 读卡器主控" },
            { "05E3:0608", "GL850G USB 2.0 集线器芯片" },
            { "05E3:0610", "GL3510 / GL3520 USB 2.0 集线器端口" },
            { "05E3:0620", "GL3510 / GL3520 USB 3.0 集线器芯片" },
            { "05E3:0626", "GL3523 USB 3.1 集线器芯片" },

            // Realtek (0BDA)
            { "0BDA:0119", "RTS5129 USB 2.0 读卡器主控" },
            { "0BDA:0129", "RTS5129 / RTS5139 USB 2.0 读卡器主控" },
            { "0BDA:0138", "RTS5138 USB 2.0 读卡器主控" },
            { "0BDA:0139", "RTS5139 USB 2.0 读卡器主控" },
            { "0BDA:0151", "RTS5151 USB 2.0 读卡器主控" },
            { "0BDA:0158", "RTS5158E / RTS5159 USB 2.0 读卡器主控" },
            { "0BDA:0159", "RTS5159 USB 2.0 读卡器主控" },
            { "0BDA:0169", "RTS5169 USB 2.0 读卡器主控" },
            { "0BDA:0177", "RTS5177 USB 2.0 读卡器主控" },
            { "0BDA:0301", "RTS5301 USB 3.0 读卡器主控" },
            { "0BDA:0306", "RTS5306 USB 3.0 读卡器主控" },
            { "0BDA:0307", "RTS5307 USB 3.0 读卡器主控" },
            { "0BDA:0309", "RTS5309 USB 3.0 读卡器主控" },
            { "0BDA:0315", "RTS5315 USB 3.0 读卡器主控" },
            { "0BDA:0316", "RTS5306E / RTS5316 USB 3.0 读卡器主控" },
            { "0BDA:0317", "RTS5317 USB 3.0 读卡器主控" },
            { "0BDA:0321", "RTS5321 USB 3.0 UHS-II 读卡器主控" },
            { "0BDA:0326", "RTS5326 USB 3.0 读卡器主控" },
            { "0BDA:0328", "RTS5328 USB 3.1 Gen1 读卡器主控" },
            { "0BDA:0329", "RTS5329 USB 3.1 Gen1 UHS-II 读卡器主控" },
            { "0BDA:0351", "RTS5351 USB 3.2 读卡器主控" },
            { "0BDA:0358", "RTS5358 USB 3.2 Gen2 读卡器主控" },
            { "0BDA:9210", "RTL9210 NVMe/SATA USB 3.2 桥接主控" },

            // Super Top (14CD)
            { "14CD:1212", "Super Top MA8170 / M6116 USB 2.0 读卡器主控" },
            { "14CD:125C", "Super Top USB 2.0 读卡器主控" },
            { "14CD:125D", "Super Top USB 2.0 TF 读卡器主控" },
            { "14CD:6116", "Super Top M6116 USB 桥接主控" },
            { "14CD:6600", "Super Top USB 2.0 IDE/SATA 桥接主控" },

            // Silicon Motion (090C)
            { "090C:1000", "SM325x / SM326x / SM328x 闪存/读卡器主控" },
            { "090C:3000", "SM32xx 恢复模式 / 闪存主控" },
            { "090C:6200", "SM331 / SM334 读卡器主控" },

            // ITE Tech (048D)
            { "048D:1327", "IT1327 USB 2.0 读卡器主控" },
            { "048D:1336", "IT1336 USB 2.0 读卡器主控" },

            // JMicron (152D)
            { "152D:0578", "JMS578 USB 3.0 SATA 桥接主控" },
            { "152D:0583", "JMS583 USB 3.1 Gen2 NVMe 桥接主控" },
            { "152D:9010", "JMS901 USB 3.2 读卡器主控" },

            // ASMedia (174C)
            { "174C:55AA", "ASM1153E / ASM1051E USB 3.0 桥接主控" },
            { "174C:2362", "ASM2362 USB 3.1 Gen2 NVMe 桥接主控" }
        };

        // Regex patterns to extract explicit chip model numbers from SCSI INQUIRY or iProduct strings
        private static readonly Regex[] ChipModelPatterns = new Regex[]
        {
            new Regex(@"\b(AU[0-9]{4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(GL[0-9]{3,4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(RTS[0-9]{4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(RTL[0-9]{4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(SM[0-9]{3,4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(JMS[0-9]{3,4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(ASM[0-9]{4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(IT[0-9]{4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(IS[0-9]{3,4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(MA[0-9]{4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(VL[0-9]{3,4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(NS[0-9]{4}[A-Z0-9\-]*)\b", RegexOptions.IgnoreCase),
            new Regex(@"\b(USB22[0-9]{2}|USB26[0-9]{2})\b", RegexOptions.IgnoreCase)
        };

        public static string LookupVendorName(string vidHex, out bool isControllerVendor)
        {
            isControllerVendor = false;
            if (string.IsNullOrEmpty(vidHex)) return string.Empty;

            string name;
            if (CardReaderVendorMap.TryGetValue(vidHex, out name))
            {
                isControllerVendor = true;
                return name;
            }
            if (GeneralVendorMap.TryGetValue(vidHex, out name))
            {
                return name;
            }
            return string.Empty;
        }

        public static ChipGuessResult AnalyzeDevice(UsbTreeNode node)
        {
            ChipGuessResult result = new ChipGuessResult();
            if (node == null) return result;

            if (node.Kind == UsbNodeKind.HostController)
            {
                result.BrandName = "USB 主机控制器 (Host Controller)";
                result.SuspectedModel = !string.IsNullOrEmpty(node.PnpDeviceDesc) ? node.PnpDeviceDesc : node.DisplayName;
                result.CategoryBadge = "主机控制器";
                result.Evidence = "PCI / ACPI 系统总线 USB 控制器节点";
                return result;
            }
            if (node.Kind == UsbNodeKind.RootHub)
            {
                result.BrandName = "USB 根集线器 (Root Hub)";
                result.SuspectedModel = string.Format("共 {0} 个下游端口", node.NumberOfPorts);
                result.CategoryBadge = "根集线器";
                result.Evidence = "系统 USB 根集线器，展开子节点查看各端口连接设备";
                return result;
            }
            if (node.Kind == UsbNodeKind.EmptyPort)
            {
                result.BrandName = "空闲端口";
                result.SuspectedModel = string.Format("端口 Port {0} 当前未连接设备", node.PortNumber);
                result.CategoryBadge = "空端口";
                result.Evidence = "插入 USB 读卡器或外设后将自动检测并绿色高亮";
                return result;
            }

            string vid = node.Descriptor != null ? node.Descriptor.VidHex : string.Empty;
            string pid = node.Descriptor != null ? node.Descriptor.PidHex : string.Empty;
            string vidPid = (!string.IsNullOrEmpty(vid) && !string.IsNullOrEmpty(pid)) ? (vid + ":" + pid) : string.Empty;

            bool isControllerVendor;
            string mappedVendor = LookupVendorName(vid, out isControllerVendor);
            result.IsKnownControllerVendor = isControllerVendor;

            List<string> evidences = new List<string>();

            // Determine brand name
            if (!string.IsNullOrEmpty(mappedVendor))
            {
                result.BrandName = mappedVendor;
                evidences.Add(string.Format("VID 字典匹配 ({0})", vid));
            }
            else if (node.Descriptor != null && !string.IsNullOrEmpty(node.Descriptor.ManufacturerString))
            {
                result.BrandName = node.Descriptor.ManufacturerString;
                evidences.Add("来自 USB iManufacturer 字符串描述符");
            }
            else if (!string.IsNullOrEmpty(vid))
            {
                result.BrandName = string.Format("未知厂商 (VID: {0})", vid);
            }

            // Determine category
            bool isHub = node.Kind == UsbNodeKind.ExternalHub;
            bool isStorage = node.IsMassStorageOrReader;
            bool hasRemovable = false;
            bool mentionsCardReader = false;

            string combinedText = ((node.Descriptor != null ? node.Descriptor.ProductString : "") + " "
                + (node.Descriptor != null ? node.Descriptor.ManufacturerString : "") + " "
                + node.PnpFriendlyName + " " + node.PnpDeviceDesc).ToLowerInvariant();

            if (combinedText.Contains("card") || combinedText.Contains("reader") || combinedText.Contains("sd/mmc")
                || combinedText.Contains("sdhc") || combinedText.Contains("sdxc") || combinedText.Contains("microsd")
                || combinedText.Contains("cf/md") || combinedText.Contains("读卡"))
            {
                mentionsCardReader = true;
            }

            // Inspect SCSI INQUIRY strings for chip models & card reader hints
            string scsiExtractedChip = string.Empty;
            string scsiSummary = string.Empty;

            if (node.ScsiDevices != null)
            {
                foreach (ScsiInquiryInfo scsi in node.ScsiDevices)
                {
                    if (scsi.RemovableMedia) hasRemovable = true;

                    string scsiJoined = string.Join(" ", new string[]
                    {
                        scsi.VendorId ?? "",
                        scsi.ProductId ?? "",
                        scsi.ProductRevision ?? "",
                        scsi.UsbstorVen ?? "",
                        scsi.UsbstorProd ?? ""
                    }).Trim();

                    string lowerScsi = scsiJoined.ToLowerInvariant();
                    if (lowerScsi.Contains("card") || lowerScsi.Contains("reader") || lowerScsi.Contains("sd")
                        || lowerScsi.Contains("mmc") || lowerScsi.Contains("tf") || lowerScsi.Contains("cf")
                        || lowerScsi.Contains("ms") || lowerScsi.Contains("sm/xd"))
                    {
                        mentionsCardReader = true;
                    }

                    if (string.IsNullOrEmpty(scsiSummary) && (!string.IsNullOrEmpty(scsi.VendorId) || !string.IsNullOrEmpty(scsi.ProductId)))
                    {
                        scsiSummary = (scsi.VendorId + " " + scsi.ProductId).Trim();
                        if (!string.IsNullOrEmpty(scsi.ProductRevision))
                        {
                            scsiSummary += " (Rev " + scsi.ProductRevision + ")";
                        }
                    }

                    if (string.IsNullOrEmpty(scsiExtractedChip))
                    {
                        scsiExtractedChip = MatchChipPattern(scsiJoined);
                    }
                }
            }

            // Also scan USB iProduct / iManufacturer for explicit chip model
            string usbExtractedChip = string.Empty;
            if (node.Descriptor != null)
            {
                usbExtractedChip = MatchChipPattern((node.Descriptor.ManufacturerString ?? "") + " " + (node.Descriptor.ProductString ?? ""));
            }

            // Check exact VID:PID known model table
            string pidMatchedModel = string.Empty;
            if (!string.IsNullOrEmpty(vidPid))
            {
                KnownVidPidModels.TryGetValue(vidPid, out pidMatchedModel);
            }

            // Pick best suspected chip model
            if (!string.IsNullOrEmpty(scsiExtractedChip))
            {
                result.SuspectedModel = scsiExtractedChip;
                evidences.Add("SCSI INQUIRY 直接暴露主控型号");
                if (!string.IsNullOrEmpty(pidMatchedModel))
                {
                    result.SuspectedModel += "  |  " + pidMatchedModel;
                    evidences.Add(string.Format("VID:PID ({0}) 型号库佐证", vidPid));
                }
            }
            else if (!string.IsNullOrEmpty(pidMatchedModel))
            {
                result.SuspectedModel = pidMatchedModel;
                evidences.Add(string.Format("VID:PID ({0}) 主控数据库命中", vidPid));
                if (!string.IsNullOrEmpty(scsiSummary))
                {
                    evidences.Add("SCSI 标识: " + scsiSummary);
                }
            }
            else if (!string.IsNullOrEmpty(usbExtractedChip))
            {
                result.SuspectedModel = usbExtractedChip;
                evidences.Add("USB 字符串描述符包含主控型号");
            }
            else if (!string.IsNullOrEmpty(scsiSummary))
            {
                result.SuspectedModel = scsiSummary;
                evidences.Add("来自 SCSI INQUIRY 厂商/产品标识");
            }
            else if (node.Descriptor != null && !string.IsNullOrEmpty(node.Descriptor.ProductString))
            {
                result.SuspectedModel = node.Descriptor.ProductString;
                evidences.Add("来自 USB iProduct 产品描述符");
            }
            else if (!string.IsNullOrEmpty(node.PnpFriendlyName))
            {
                result.SuspectedModel = node.PnpFriendlyName;
            }
            else if (!string.IsNullOrEmpty(node.PnpDeviceDesc))
            {
                result.SuspectedModel = node.PnpDeviceDesc;
            }

            // Infer Brand from extracted chip prefix if VID wasn't in our map (e.g. OEM-rebranded VID!)
            if (!isControllerVendor)
            {
                string inferredFromChip = InferBrandFromModelPrefix(scsiExtractedChip + " " + usbExtractedChip);
                if (!string.IsNullOrEmpty(inferredFromChip))
                {
                    result.BrandName = inferredFromChip + (string.IsNullOrEmpty(mappedVendor) ? "" : " (OEM: " + mappedVendor + ")");
                    result.IsKnownControllerVendor = true;
                    evidences.Add("通过芯片型号前缀反推原厂主控（可能为 OEM 定制 VID）");
                }
            }

            // Category badge
            if (isHub)
            {
                result.CategoryBadge = "USB 集线器 (Hub)";
            }
            else if (isStorage && (mentionsCardReader || hasRemovable || isControllerVendor))
            {
                result.CategoryBadge = mentionsCardReader ? "USB 读卡器" : "USB 读卡器 / 大容量存储";
                result.IsCardReaderLikely = true;
            }
            else if (isStorage)
            {
                result.CategoryBadge = "USB 大容量存储设备";
                result.IsCardReaderLikely = true;
            }
            else
            {
                result.CategoryBadge = DescribePrimaryUsbClass(node.Descriptor);
            }

            result.Evidence = evidences.Count > 0 ? string.Join(" · ", evidences.ToArray()) : "基础 USB 描述符枚举";
            return result;
        }

        private static string MatchChipPattern(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            foreach (Regex rx in ChipModelPatterns)
            {
                Match m = rx.Match(text);
                if (m.Success)
                {
                    return m.Groups[1].Value.ToUpperInvariant();
                }
            }
            return string.Empty;
        }

        private static string InferBrandFromModelPrefix(string model)
        {
            if (string.IsNullOrEmpty(model)) return string.Empty;
            string u = model.Trim().ToUpperInvariant();
            if (u.Contains("AU6") || u.Contains("AU8")) return "台湾安国 Alcor Micro";
            if (u.Contains("GL8") || u.Contains("GL32")) return "台湾创惟 Genesys Logic";
            if (u.Contains("RTS5") || u.Contains("RTL9")) return "瑞昱 Realtek";
            if (u.Contains("SM32") || u.Contains("SM33")) return "慧荣 Silicon Motion (SMI)";
            if (u.Contains("JMS")) return "智微 JMicron";
            if (u.Contains("ASM")) return "祥硕 ASMedia";
            if (u.Contains("IT13")) return "联阳 ITE Tech";
            if (u.Contains("MA81") || u.Contains("M6116")) return "超科 Super Top";
            return string.Empty;
        }

        public static string DescribeUsbClass(byte cls)
        {
            switch (cls)
            {
                case 0x00: return "00h (由接口描述符定义)";
                case 0x01: return "01h (音频 Audio)";
                case 0x02: return "02h (通信 CDC)";
                case 0x03: return "03h (人机接口 HID)";
                case 0x05: return "05h (物理设备)";
                case 0x06: return "06h (静态图像 Imaging)";
                case 0x07: return "07h (打印机 Printer)";
                case 0x08: return "08h (大容量存储 Mass Storage)";
                case 0x09: return "09h (集线器 Hub)";
                case 0x0A: return "0Ah (CDC-Data)";
                case 0x0B: return "0Bh (智能卡 Smart Card)";
                case 0x0E: return "0Eh (视频 Video)";
                case 0xE0: return "E0h (无线控制器 Wireless)";
                case 0xEF: return "EFh (复合设备 Miscellaneous)";
                case 0xFE: return "FEh (应用特定)";
                case 0xFF: return "FFh (厂商自定义 Vendor Specific)";
                default: return string.Format("{0:X2}h", cls);
            }
        }

        public static string DescribePrimaryUsbClass(UsbDeviceDescriptorInfo desc)
        {
            if (desc == null || !desc.HasDescriptor) return "USB 设备";
            if (desc.Interfaces != null && desc.Interfaces.Count > 0)
            {
                bool hasHid = false, hasAudio = false, hasVideo = false, hasWireless = false;
                foreach (UsbInterfaceInfo iface in desc.Interfaces)
                {
                    if (iface.InterfaceClass == 0x08) return "USB 大容量存储设备";
                    if (iface.InterfaceClass == 0x03) hasHid = true;
                    if (iface.InterfaceClass == 0x01) hasAudio = true;
                    if (iface.InterfaceClass == 0x0E) hasVideo = true;
                    if (iface.InterfaceClass == 0xE0) hasWireless = true;
                }
                if (hasVideo) return "USB 视频/摄像头";
                if (hasAudio) return "USB 音频设备";
                if (hasWireless) return "USB 无线/蓝牙控制器";
                if (hasHid) return "USB HID 键鼠/输入设备";
            }
            if (desc.DeviceClass == 0x09) return "USB 集线器 (Hub)";
            if (desc.DeviceClass == 0xE0) return "USB 无线/蓝牙控制器";
            if (desc.DeviceClass == 0xEF) return "USB 复合设备";
            return "USB 外设";
        }

        // SD Association Manufacturer ID (MID) table for native SD bus devices
        private static readonly Dictionary<string, string> SdMidVendors = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            { "01", "Panasonic 松下" },
            { "02", "Toshiba / Kioxia 东芝/铠侠 (BiCS Flash)" },
            { "03", "SanDisk / Western Digital 闪迪/西数" },
            { "1B", "Samsung 三星 (V-NAND)" },
            { "1D", "AData 威刚" },
            { "27", "Phison 群联方案 (常见金士顿/OEM)" },
            { "28", "Lexar 雷克沙" },
            { "41", "Kingston 金士顿" },
            { "74", "Transcend 创见 / Jiayu" },
            { "82", "Sony 索尼" },
            { "9C", "Longsys / YMTC 江波龙 / 长江存储方案" },
            { "AD", "Longsys 江波龙 / Lexar" }
        };

        public static void AnalyzeFlashInfo(ScsiInquiryInfo scsi, UsbTreeNode parentNode)
        {
            if (scsi == null || scsi.HealthAndCapacity == null) return;
            StorageHealthAndCapacityInfo hc = scsi.HealthAndCapacity;

            if (!hc.MediaPresent)
            {
                hc.FlashSummary = "未插卡 / 空槽位";
                hc.FlashDetailNote = "当前读卡器槽位未检测到存储卡，插入 SD/TF 卡后点击刷新可查看容量与介质状态。";
                return;
            }

            // 1. Check SD bus MID in PnP Instance ID (native SDHCI slot)
            Match sdMidMatch = Regex.Match(scsi.PnpInstanceId ?? "", @"SD\\VID_([0-9A-F]{2})&OID_([0-9A-F]{4})&PID_([^&\\]+)", RegexOptions.IgnoreCase);
            if (sdMidMatch.Success)
            {
                string mid = sdMidMatch.Groups[1].Value.ToUpperInvariant();
                string oid = sdMidMatch.Groups[2].Value.ToUpperInvariant();
                string pnm = sdMidMatch.Groups[3].Value;
                string midVendor;
                if (!SdMidVendors.TryGetValue(mid, out midVendor))
                {
                    midVendor = "未知 SD MID (0x" + mid + ")";
                }
                hc.FlashSummary = string.Format("{0} (SD CID: MID=0x{1}, OID=0x{2}, PNM={3})", midVendor, mid, oid, pnm);
                hc.FlashDetailNote = "直接从 SD 总线 CID 寄存器解析出存储卡原厂 MID 与产品名。";
                return;
            }

            // 2. Check ATA IDENTIFY Model (USB SSD / SATA bridge)
            if (!string.IsNullOrEmpty(hc.AtaModel))
            {
                string nandHint = InferNandVendorFromModel(hc.AtaModel);
                hc.FlashSummary = !string.IsNullOrEmpty(nandHint)
                    ? string.Format("{0}  ({1})", nandHint, hc.AtaModel)
                    : (hc.IsSsd ? ("SSD 闪存介质: " + hc.AtaModel) : ("磁盘介质: " + hc.AtaModel));
                hc.FlashDetailNote = "来自 SAT ATA IDENTIFY (0xEC) 底层透传识别（固件: " + (string.IsNullOrEmpty(hc.AtaFirmware) ? "-" : hc.AtaFirmware) + "）。";
                return;
            }

            // 3. Check SCSI Vendor / Product / USB Strings for branded Flash / Card / SSD identifiers
            string probe = string.Join(" ", new string[]
            {
                scsi.VendorId ?? "",
                scsi.ProductId ?? "",
                parentNode != null && parentNode.Descriptor != null ? (parentNode.Descriptor.ManufacturerString ?? "") : "",
                parentNode != null && parentNode.Descriptor != null ? (parentNode.Descriptor.ProductString ?? "") : ""
            });

            string brandNandHint = InferNandVendorFromModel(probe);
            if (!string.IsNullOrEmpty(brandNandHint))
            {
                hc.FlashSummary = brandNandHint + "（由设备/SCSI 型号推测）";
                hc.FlashDetailNote = "标准 USBSTOR 协议无法直接读取裸片 Flash ID；当前依据厂商与产品型号推测颗粒体系。";
                return;
            }

            // 4. Honest technical explanation for standard USB card readers
            hc.FlashSummary = "USB 读卡器桥接层已屏蔽卡内颗粒 ID";
            hc.FlashDetailNote = "标准 USBSTOR 读卡器仅向上暴露读卡器主控（如创惟/安国/瑞昱），SD/TF 卡自身主控及 USB 桥接层均屏蔽了底层 NAND Flash ID / SD CID 寄存器；若为 U 盘裸片颗粒识别，需使用对应主控专用量产/FlashID 工具。";
        }

        private static string InferNandVendorFromModel(string text)
        {
            if (string.IsNullOrEmpty(text)) return string.Empty;
            string u = text.ToUpperInvariant();
            if (u.Contains("SAMSUNG") || u.Contains("MZ-")) return "三星 Samsung (V-NAND 颗粒)";
            if (u.Contains("KIOXIA") || u.Contains("TOSHIBA") || u.Contains("EXCERIA")) return "铠侠/东芝 Kioxia (BiCS Flash 颗粒)";
            if (u.Contains("SANDISK") || u.Contains("WD ") || u.Contains("WDS") || u.Contains("WDC")) return "闪迪/西部数据 SanDisk/WD (BiCS Flash 颗粒)";
            if (u.Contains("CRUCIAL") || u.Contains("MICRON") || u.Contains("CT500") || u.Contains("CT1000") || u.Contains("CT2000")) return "美光 Micron / Crucial 颗粒";
            if (u.Contains("HYNIX") || u.Contains("HFS") || u.Contains("HFM") || u.Contains("SHGP")) return "SK 海力士 Hynix 颗粒";
            if (u.Contains("YMTC") || u.Contains("ZHITAI") || u.Contains("TIPLUS") || u.Contains("TIPRO") || u.Contains("PC005") || u.Contains("SC001")) return "长江存储 YMTC (Xtacking 颗粒)";
            if (u.Contains("INTEL") || u.Contains("SOLIDIGM") || u.Contains("SSDP")) return "Intel / Solidigm 颗粒";
            if (u.Contains("KINGSTON") || u.Contains("SNV2") || u.Contains("KC3000")) return "金士顿 Kingston 方案";
            if (u.Contains("LEXAR") || u.Contains("NM620") || u.Contains("NM790")) return "雷克沙 Lexar / 江波龙方案";
            if (u.Contains("TRANSCEND")) return "创见 Transcend 存储方案";
            return string.Empty;
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "0 B";
            string[] units = new string[] { "B", "KB", "MB", "GB", "TB" };
            double val = bytes;
            int idx = 0;
            while (val >= 1024.0 && idx < units.Length - 1)
            {
                val /= 1024.0;
                idx++;
            }
            return string.Format("{0:0.##} {1}", val, units[idx]);
        }

        public static string EstimateNominalCapacity(long bytes)
        {
            if (bytes <= 0) return string.Empty;
            double decGb = bytes / 1000000000.0;
            if (decGb < 0.9) return string.Format("约 {0:0} MB", bytes / 1000000.0);

            double[] stdGb = new double[] { 1, 2, 4, 8, 16, 32, 64, 128, 256, 512, 1000, 1024, 2000, 2048, 4000, 4096, 8000 };
            foreach (double std in stdGb)
            {
                if (decGb >= std * 0.88 && decGb <= std * 1.06)
                {
                    if (std >= 1000)
                    {
                        return string.Format("标称 {0:0} TB", std / 1000.0);
                    }
                    return string.Format("标称 {0:0} GB", std);
                }
            }
            return string.Format("十进制 {0:0.##} GB", decGb);
        }
    }
}
