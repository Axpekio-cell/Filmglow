#import <Foundation/Foundation.h>
#import <ImageCaptureCore/ImageCaptureCore.h>
#import <IOKit/IOKitLib.h>

static const uint16_t Panasonic = 0x04da, LumixUSB = 0x2382;
static const uint16_t PtpOk = 0x2001;
static const uint16_t GetDeviceInfo = 0x1001, GetObjectInfo = 0x1008, GetObject = 0x1009;
static const uint16_t PanasonicEventInfo = 0x9401, Release = 0x9404, GetTarget = 0x940a, SetTarget = 0x940b;
static const uint16_t LiveControl = 0x9412, GetLiveFormat = 0x9414, SetLiveFormat = 0x9415, LiveFrame = 0x9706;
static const uint32_t CurrentLiveFormat = 0x0d800011, SupportedLiveFormats = 0x0d800012;
static const uint32_t StartLive = 0x0d000010, StopLive = 0x0d000011;
static const uint32_t StillRelease = 0x03000011, ReadTarget = 0x08000090, TargetProperty = 0x08000091;

static void Report(NSString *kind, NSString *message) {
    NSData *line = [NSJSONSerialization dataWithJSONObject:@{@"kind":kind, @"message":message ?: @""} options:0 error:NULL];
    fwrite(line.bytes, 1, line.length, stdout);
    fputc('\n', stdout);
    fflush(stdout);
}

static uint16_t U16(NSData *data, NSUInteger offset) {
    if (data.length < offset + 2) return 0;
    const uint8_t *p = (const uint8_t *)data.bytes + offset;
    return (uint16_t)p[0] | (uint16_t)p[1] << 8;
}

static uint32_t U32(NSData *data, NSUInteger offset) {
    return (uint32_t)U16(data, offset) | (uint32_t)U16(data, offset + 2) << 16;
}

static void Append16(NSMutableData *data, uint16_t v) {
    const uint8_t bytes[] = {v & 0xff, v >> 8};
    [data appendBytes:bytes length:sizeof(bytes)];
}

static void Append32(NSMutableData *data, uint32_t v) {
    Append16(data, v & 0xffff);
    Append16(data, v >> 16);
}

static NSData *Command(uint16_t code, uint32_t transaction, NSArray<NSNumber *> *arguments) {
    NSMutableData *data = [NSMutableData data];
    Append32(data, (uint32_t)(12 + arguments.count * 4));
    Append16(data, 1);
    Append16(data, code);
    Append32(data, transaction);
    for (NSNumber *arg in arguments) Append32(data, arg.unsignedIntValue);
    return data;
}

// The four 16-bit fields are an opaque camera profile except for height, width and FPS.
static uint64_t LiveFormatArea(NSData *format) {
    return (uint64_t)U16(format, 0) * U16(format, 2);
}

static BOOL ValidLiveFormat(NSData *format) {
    if (format.length != 8) return NO;
    uint16_t height = U16(format, 0), width = U16(format, 2);
    return height >= 120 && height <= 8192 && width >= 160 && width <= 8192;
}

static NSData *CurrentFormat(NSData *reply) {
    if (reply.length < 16 || U32(reply, 0) != CurrentLiveFormat ||
        U32(reply, 4) < 8 || U32(reply, 4) > reply.length - 8) return nil;
    NSData *result = [reply subdataWithRange:NSMakeRange(8, 8)];
    return ValidLiveFormat(result) ? result : nil;
}

static NSArray<NSData *> *AvailableFormats(NSData *reply) {
    if (reply.length < 12 || U32(reply, 0) != SupportedLiveFormats) return @[];
    NSUInteger size = U32(reply, 4), count = U16(reply, 8), stride = U16(reply, 10);
    if (size < 4 || size > reply.length - 8 || stride != 8 || count > (size - 4) / stride) return @[];
    NSMutableArray<NSData *> *formats = [NSMutableArray array];
    for (NSUInteger i = 0; i < count; i++) {
        NSData *format = [reply subdataWithRange:NSMakeRange(12 + i * stride, stride)];
        if (ValidLiveFormat(format)) [formats addObject:format];
    }
    return formats;
}

static NSData *LargestLiveFormat(NSArray<NSData *> *formats) {
    NSData *best = nil;
    for (NSData *format in formats) {
        uint64_t area = LiveFormatArea(format), bestArea = LiveFormatArea(best);
        if (area > bestArea || (area == bestArea && U16(format, 6) > U16(best, 6))) best = format;
    }
    return best;
}

static NSString *LiveFormatLabel(NSData *format) {
    return [NSString stringWithFormat:@"%u × %u", U16(format, 2), U16(format, 0)];
}

static NSData *EncodeLiveFormat(NSData *format) {
    NSMutableData *data = [NSMutableData dataWithCapacity:16];
    Append32(data, CurrentLiveFormat);
    Append32(data, 8);
    [data appendData:format];
    return data;
}

static NSString *ReadString(NSData *data, NSUInteger *offset) {
    if (*offset >= data.length) return nil;
    const uint8_t *bytes = data.bytes;
    NSUInteger count = bytes[(*offset)++];
    if (count == 0) return @"";
    if (count > (data.length - *offset) / 2) { *offset = data.length; return nil; }
    NSString *name = [[NSString alloc] initWithBytes:bytes + *offset length:(count - 1) * 2 encoding:NSUTF16LittleEndianStringEncoding];
    *offset += count * 2;
    return name;
}

static NSString *DeviceModel(NSData *data) {
    NSUInteger offset = 8;
    if (!ReadString(data, &offset) || offset + 2 > data.length) return nil;
    offset += 2;
    for (int i = 0; i < 5; i++) {
        if (offset + 4 > data.length) return nil;
        NSUInteger count = U32(data, offset);
        offset += 4;
        if (count > (data.length - offset) / 2) return nil;
        offset += count * 2;
    }
    if (!ReadString(data, &offset)) return nil;
    return ReadString(data, &offset);
}

static NSData *Jpeg(NSData *data) {
    if (data.length < 4 || data.length > 8 * 1024 * 1024) return nil;
    const uint8_t *bytes = data.bytes;
    NSUInteger start = NSNotFound;
    for (NSUInteger i = 0; i + 2 < data.length; i++)
        if (bytes[i] == 0xff && bytes[i + 1] == 0xd8 && bytes[i + 2] == 0xff) { start = i; break; }
    if (start == NSNotFound) return nil;
    for (NSUInteger i = data.length - 1; i > start + 2; i--)
        if (bytes[i - 1] == 0xff && bytes[i] == 0xd9)
            return [data subdataWithRange:NSMakeRange(start, i - start + 1)];
    return nil;
}

static NSString *FindUSBModel(void) {
    io_iterator_t iterator = IO_OBJECT_NULL;
    if (IOServiceGetMatchingServices(kIOMainPortDefault, IOServiceMatching("IOUSBHostDevice"), &iterator) != KERN_SUCCESS)
        return nil;
    NSString *name = nil;
    io_service_t service;
    while ((service = IOIteratorNext(iterator))) {
        NSNumber *vendor = CFBridgingRelease(IORegistryEntryCreateCFProperty(service, CFSTR("idVendor"), kCFAllocatorDefault, 0));
        NSNumber *product = CFBridgingRelease(IORegistryEntryCreateCFProperty(service, CFSTR("idProduct"), kCFAllocatorDefault, 0));
        if (vendor.unsignedShortValue == Panasonic && product.unsignedShortValue == LumixUSB) {
            NSString *productName = CFBridgingRelease(IORegistryEntryCreateCFProperty(service, CFSTR("USB Product Name"), kCFAllocatorDefault, 0));
            if ([productName isEqualToString:@"DC-S5M2X"]) name = productName;
        }
        IOObjectRelease(service);
        if (name) break;
    }
    IOObjectRelease(iterator);
    return name;
}

typedef void (^Response)(NSData *data, uint16_t code, NSError *error);

@interface LumixCamera : NSObject <ICDeviceBrowserDelegate, ICCameraDeviceDelegate, ICCameraDeviceDownloadDelegate>
@property (strong) ICDeviceBrowser *browser;
@property (strong) ICCameraDevice *camera;
@property (copy) NSString *usbModel;
@property (copy) NSString *imagePath;
@property (copy) NSString *folder;
@property (copy) NSString *shotFolder;
@property (strong) NSData *originalLiveFormat;
@property BOOL cameraDefaultQuality, queuedFocusShot, focusShot;
@property (copy) NSString *downloadFolder;
@property (copy) NSString *finalPath;
@property (strong) NSMutableOrderedSet<NSNumber *> *objects;
@property (strong) NSMutableOrderedSet<NSNumber *> *eventInfo;
@property (strong) NSMutableDictionary<NSNumber *, ICCameraFile *> *files;
@property (strong) NSMutableSet<NSNumber *> *acknowledged;
@property (strong) NSMutableSet<NSNumber *> *acceptedObjects;
@property (strong) NSMutableDictionary<NSNumber *, NSNumber *> *objectRetries;
@property (strong) NSDate *shotDeadline;
@property (strong) NSNumber *oldTarget;
@property uint32_t transaction, activeTransaction;
@property NSUInteger emptyFrames;
@property BOOL receivedLiveFrame, retryQualityAfterFirstFrame;
@property NSUInteger downloadGeneration;
@property BOOL open, live, closing, queuedShot, shooting, saving, catalogReady;
- (void)writeCaptureTarget:(uint16_t)target done:(Response)done;
- (void)start;
- (void)stop;
@end

@implementation LumixCamera

- (void)send:(uint16_t)operation args:(NSArray<NSNumber *> *)args data:(NSData *)outData done:(Response)done {
    if (!self.open || self.activeTransaction) return;
    uint32_t tid = ++self.transaction;
    self.activeTransaction = tid;
    [self.camera requestSendPTPCommand:Command(operation, tid, args) outData:outData
        completion:^(NSData *payload, NSData *response, NSError *error) {
        dispatch_async(dispatch_get_main_queue(), ^{
            if (self.activeTransaction != tid) return;
            self.activeTransaction = 0;
            NSData *result = payload;
            uint16_t code = U16(response, 4) == 3 ? U16(response, 6) : 0;
            if (code == 0 && U16(payload, 4) == 3) {
                code = U16(payload, 6);
                result = response;
            }
            if (result.length >= 12 && U32(result, 0) == result.length &&
                U16(result, 4) == 2 && U16(result, 6) == operation)
                result = [result subdataWithRange:NSMakeRange(12, result.length - 12)];
            done(result, code, error);
        });
    }];
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (operation == GetObject ? 45 : 10) * NSEC_PER_SEC),
        dispatch_get_main_queue(), ^{
        if (self.activeTransaction != tid) return;
        if (!self.cameraDefaultQuality && (operation == GetLiveFormat || operation == SetLiveFormat)) {
            Report(@"quality", @"相机未响应实时画质设置，将用原画质重连。");
            [self.camera requestCloseSession];
            exit(3);
        }
        Report(@"error", [NSString stringWithFormat:@"PTP 0x%04X 等待超时，已关闭相机会话。", operation]);
        [self.camera requestCloseSession];
        exit(2);
    });
}

- (BOOL)success:(uint16_t)code error:(NSError *)error action:(NSString *)action {
    if (!error && code == PtpOk) return YES;
    NSString *detail = error ? [NSString stringWithFormat:@"%@ (%ld)", error.domain, (long)error.code]
                             : [NSString stringWithFormat:@"PTP 0x%04X", code];
    Report(@"warning", [NSString stringWithFormat:@"%@ · %@", action, detail]);
    return NO;
}

- (void)start {
    self.objects = [NSMutableOrderedSet orderedSet];
    self.eventInfo = [NSMutableOrderedSet orderedSet];
    self.files = [NSMutableDictionary dictionary];
    self.acknowledged = [NSMutableSet set];
    self.acceptedObjects = [NSMutableSet set];
    self.objectRetries = [NSMutableDictionary dictionary];
    self.usbModel = FindUSBModel();
    if (self.usbModel) Report(@"usb", @"USB 已检测到 Panasonic DC-S5M2X (04DA:2382)");
    else Report(@"usb", @"USB 正在查找 Panasonic DC-S5M2X");
    self.browser = [ICDeviceBrowser new];
    self.browser.delegate = self;
    self.browser.browsedDeviceTypeMask = (ICDeviceTypeMask)(ICDeviceTypeMaskCamera | ICDeviceLocationTypeMaskLocal);
    [self.browser start];
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 12 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        if (self.camera || self.closing) return;
        Report(@"error", self.usbModel
               ? @"USB 已识别，macOS 未打开相机会话。确认机身处于 PC(Tether)，并退出其他联机软件后重试。"
               : @"macOS 未发现 DC-S5M2X。确认数据线已连接，并在机身选择 PC(Tether)。");
        [self stop];
    });
}

- (void)deviceBrowser:(ICDeviceBrowser *)browser didAddDevice:(ICDevice *)device moreComing:(BOOL)more {
    if (self.camera || ![device isKindOfClass:ICCameraDevice.class]) return;
    BOOL usbPair = device.usbVendorID == Panasonic && device.usbProductID == LumixUSB;
    BOOL matchingName = self.usbModel && [device.name localizedCaseInsensitiveContainsString:@"S5M2X"];
    if (!usbPair && !matchingName) return;
    self.camera = (ICCameraDevice *)device;
    self.camera.delegate = self;
    Report(@"session", @"macOS 已发现相机，正在打开 PTP 会话");
    [self.camera requestOpenSession];
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 25 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        if (self.open || self.closing) return;
        Report(@"error", @"macOS 发现了相机，但打开 PTP 会话超时。退出其他联机软件，再点「重新连接」。");
        [self stop];
    });
}

- (void)device:(ICDevice *)device didOpenSessionWithError:(NSError *)error {
    if (error) {
        [self success:0 error:error action:@"无法打开相机会话"];
        [self stop];
        return;
    }
    self.open = YES;
    if (self.closing) { [self tick]; return; }
    [self send:GetDeviceInfo args:@[] data:nil done:^(NSData *data, uint16_t code, NSError *err) {
        NSString *name = code == PtpOk && !err ? DeviceModel(data) : nil;
        if (name.length == 0 && !self.usbModel) [self success:code error:err action:@"读取 PTP 机型"];
        NSString *reported = name.length > 0 ? name : self.usbModel;
        if (![reported localizedCaseInsensitiveContainsString:@"S5M2X"]) {
            Report(@"error", @"连接的 PTP 设备未确认是 DC-S5M2X。");
            [self stop];
            return;
        }
        Report(@"session", [NSString stringWithFormat:@"PTP 已连接 · %@", reported]);
        if (self.closing) { [self tick]; return; }
        if (self.cameraDefaultQuality) {
            Report(@"quality", @"已选择相机当前的实时取景画质");
            [self startLive];
        } else [self configureLiveQuality];
    }];
}

- (void)configureLiveQuality {
    [self send:GetLiveFormat args:@[@(CurrentLiveFormat)] data:nil done:^(NSData *data, uint16_t code, NSError *error) {
        if (self.closing) { [self tick]; return; }
        NSData *original = !error && code == PtpOk ? CurrentFormat(data) : nil;
        if (!original) {
            Report(@"quality", [NSString stringWithFormat:@"当前画质读取失败 · PTP 0x%04X，沿用相机画质", code]);
            self.retryQualityAfterFirstFrame = !self.live;
            [self finishLiveFormatCheck];
            return;
        }
        [self send:GetLiveFormat args:@[@(SupportedLiveFormats)] data:nil done:^(NSData *available, uint16_t status, NSError *failure) {
            if (self.closing) { [self tick]; return; }
            NSArray<NSData *> *formats = !failure && status == PtpOk ? AvailableFormats(available) : @[];
            NSData *best = LargestLiveFormat(formats);
            if (!best) {
                Report(@"quality", [NSString stringWithFormat:@"未返回可用画质档位 · PTP 0x%04X，沿用 %@", status, LiveFormatLabel(original)]);
                self.retryQualityAfterFirstFrame = !self.live;
                [self finishLiveFormatCheck];
                return;
            }
            NSMutableOrderedSet<NSString *> *labels = [NSMutableOrderedSet orderedSet];
            for (NSData *format in formats) [labels addObject:LiveFormatLabel(format)];
            Report(@"quality", [NSString stringWithFormat:@"相机画质档位 · %@", [labels.array componentsJoinedByString:@" / "]]);
            if (LiveFormatArea(best) <= LiveFormatArea(original)) {
                Report(@"quality", [NSString stringWithFormat:@"已使用 %@ 取景", LiveFormatLabel(original)]);
                [self finishLiveFormatCheck];
                return;
            }
            if (!self.live) { [self applyLiveFormat:best original:original]; return; }
            [self send:LiveControl args:@[@(StopLive)] data:nil
                 done:^(NSData *reply, uint16_t response, NSError *problem) {
                if (![self success:response error:problem action:@"暂停实时取景以切换画质"]) {
                    [self finishLiveFormatCheck];
                    return;
                }
                self.live = NO;
                if (self.closing) [self tick]; else [self applyLiveFormat:best original:original];
            }];
        }];
    }];
}

- (void)finishLiveFormatCheck {
    if (self.closing) [self tick];
    else if (self.live) [self next:0];
    else [self startLive];
}

- (void)applyLiveFormat:(NSData *)best original:(NSData *)original {
    [self send:SetLiveFormat args:@[@(CurrentLiveFormat)] data:EncodeLiveFormat(best)
         done:^(NSData *reply, uint16_t result, NSError *problem) {
        if ([self success:result error:problem action:@"请求最高分辨率实时取景"]) {
            self.originalLiveFormat = original;
            Report(@"quality", [NSString stringWithFormat:@"已请求 %@（原 %@）", LiveFormatLabel(best), LiveFormatLabel(original)]);
        }
        [self finishLiveFormatCheck];
    }];
}

- (void)restoreLiveQualityThen:(void (^)(void))next {
    NSData *original = self.originalLiveFormat;
    self.originalLiveFormat = nil;
    if (!original) { next(); return; }
    [self send:SetLiveFormat args:@[@(CurrentLiveFormat)] data:EncodeLiveFormat(original)
         done:^(NSData *data, uint16_t code, NSError *error) {
        [self success:code error:error action:@"恢复相机原实时取景画质"];
        next();
    }];
}

- (void)startLive {
    [self send:LiveControl args:@[@(StartLive)] data:nil done:^(NSData *payload, uint16_t status, NSError *failure) {
        self.live = [self success:status error:failure action:@"开启实时取景"];
        self.emptyFrames = self.live ? 1 : 0;
        self.receivedLiveFrame = NO;
        if (self.closing) { [self tick]; return; }
        if (!self.live && self.originalLiveFormat) {
            Report(@"quality", @"最高画质无法开始取景，正在恢复相机原画质。");
            [self restoreLiveQualityThen:^{ [self startLive]; }];
            return;
        }
        Report(@"ready", @"PTP 会话可拍摄");
        if (!self.live) Report(@"preview-error", @"取景无法启动，快门仍可独立测试。");
        [self next:.15];
    }];
}

- (void)next:(NSTimeInterval)delay {
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, (int64_t)(delay * NSEC_PER_SEC)), dispatch_get_main_queue(), ^{ [self tick]; });
}

- (void)tick {
    if (self.activeTransaction || self.saving) return;
    if (self.closing) {
        if (self.oldTarget) { [self restoreTarget]; return; }
        if (self.live) {
            self.live = NO;
            [self send:LiveControl args:@[@(StopLive)] data:nil done:^(NSData *data, uint16_t code, NSError *error) { [self tick]; }];
        } else if (self.originalLiveFormat) {
            [self restoreLiveQualityThen:^{ [self tick]; }];
        } else if (self.open) {
            self.open = NO;
            [self.camera requestCloseSession];
        } else exit(0);
        return;
    }
    if (self.queuedShot && !self.shooting) { [self beginShot]; return; }
    if (self.shooting && self.shotDeadline) {
        if (self.eventInfo.count) {
            NSNumber *tag = self.eventInfo.firstObject;
            [self.eventInfo removeObjectAtIndex:0];
            [self send:PanasonicEventInfo args:@[tag] data:nil done:^(NSData *data, uint16_t code, NSError *error) { [self next:0]; }];
            return;
        }
        if (self.objects.count) { [self inspectNextObject]; return; }
        if (self.shotDeadline.timeIntervalSinceNow <= 0) {
            [self completeShot:@"快门已触发，但在 35 秒内没有收到 RW2。检查相机是否设为 RAW，以及 SD 卡或保存目标。" success:NO];
            return;
        }
    }
    if (!self.live) { if (self.shooting) [self next:.15]; return; }
    [self send:LiveFrame args:@[] data:nil done:^(NSData *payload, uint16_t code, NSError *error) {
        NSData *frame = !error && code == PtpOk ? Jpeg(payload) : nil;
        if (frame && [frame writeToFile:self.imagePath options:NSDataWritingAtomic error:NULL]) {
            if (self.emptyFrames != 0) Report(@"live", @"实时取景正在接收 JPEG");
            self.emptyFrames = 0;
            self.receivedLiveFrame = YES;
            if (self.retryQualityAfterFirstFrame && !self.shooting && !self.queuedShot && !self.closing) {
                self.retryQualityAfterFirstFrame = NO;
                [self configureLiveQuality];
                return;
            }
        } else if (!self.shooting) {
            self.emptyFrames++;
            if (!self.receivedLiveFrame && self.originalLiveFormat && self.emptyFrames >= 24) {
                Report(@"quality", @"最高画质尚未返回画面，正在恢复相机原画质。");
                self.live = NO;
                [self send:LiveControl args:@[@(StopLive)] data:nil done:^(NSData *reply, uint16_t status, NSError *failure) {
                    [self restoreLiveQualityThen:^{ if (self.closing) [self tick]; else [self startLive]; }];
                }];
                return;
            }
            if (self.emptyFrames % 30 == 1)
                Report(@"preview-error", [NSString stringWithFormat:@"等待实时取景帧 · PTP 0x%04X%@", code,
                                           error ? [NSString stringWithFormat:@" · %@ (%ld)", error.domain, (long)error.code] : @""]);
        }
        [self next:frame ? .075 : .15];
    }];
}

- (void)beginShot {
    self.queuedShot = NO;
    self.focusShot = self.queuedFocusShot;
    self.shotFolder = self.focusShot ? self.imagePath.stringByDeletingLastPathComponent : self.folder;
    self.shooting = YES;
    self.shotDeadline = nil;
    [self.objects removeAllObjects]; [self.eventInfo removeAllObjects]; [self.files removeAllObjects];
    [self.acknowledged removeAllObjects]; [self.acceptedObjects removeAllObjects];
    [self.objectRetries removeAllObjects];
    Report(@"shooting", @"正在准备快门和存储目标");
    [self send:GetTarget args:@[@(ReadTarget)] data:nil done:^(NSData *data, uint16_t code, NSError *error) {
        if (self.closing) { [self tick]; return; }
        if (code != PtpOk || error || data.length != 10 || U32(data, 0) != TargetProperty || U32(data, 4) != 2) {
            Report(@"warning", @"无法确认相机存储目标，沿用机身设置，等待新增 RAW 文件。");
            [self trigger];
            return;
        }
        uint16_t target = U16(data, 8);
        if (target != 0) { [self trigger]; return; }
        // The copy stays on the card as well. Restore the original destination after the shot.
        [self writeCaptureTarget:2 done:^(NSData *payload, uint16_t status, NSError *failure) {
            if ([self success:status error:failure action:@"设置相机加电脑双保存"]) self.oldTarget = @(target);
            if (self.closing) [self tick]; else [self trigger];
        }];
    }];
}

- (void)writeCaptureTarget:(uint16_t)target done:(Response)done {
    NSMutableData *data = [NSMutableData data];
    Append32(data, TargetProperty); Append32(data, 2); Append16(data, target);
    [self send:SetTarget args:@[@0] data:data done:done];
}

- (void)trigger {
    self.shotDeadline = [NSDate dateWithTimeIntervalSinceNow:35];
    [self send:Release args:@[@(StillRelease)] data:nil done:^(NSData *data, uint16_t code, NSError *error) {
        if (![self success:code error:error action:@"触发快门"]) {
            [self completeShot:@"快门请求失败，可查阅诊断后手动重试。" success:NO];
            return;
        }
        Report(@"shooting", @"相机确认快门请求，等待 RW2 对象");
        [self next:.1];
    }];
}

- (void)restoreTarget {
    NSNumber *prior = self.oldTarget;
    self.oldTarget = nil;
    [self writeCaptureTarget:prior.unsignedShortValue done:^(NSData *data, uint16_t code, NSError *error) {
        [self success:code error:error action:@"恢复相机原存储目标"];
        [self tick];
    }];
}

- (void)inspectNextObject {
    NSNumber *handle = self.objects.firstObject;
    [self.objects removeObjectAtIndex:0];
    ICCameraFile *file = self.files[handle];
    if ([file.name.pathExtension caseInsensitiveCompare:@"rw2"] == NSOrderedSame && file.name.length > 0) {
        [self downloadCameraFile:file];
        return;
    }
    [self send:GetObjectInfo args:@[handle] data:nil done:^(NSData *data, uint16_t code, NSError *error) {
        NSUInteger cursor = 52;
        NSString *name = code == PtpOk && !error ? ReadString(data, &cursor) : nil;
        if (!name.length || [name.pathExtension caseInsensitiveCompare:@"rw2"] != NSOrderedSame) {
            if (error || code != PtpOk) {
                NSUInteger attempts = self.objectRetries[handle].unsignedIntegerValue;
                if (attempts < 3) {
                    self.objectRetries[handle] = @(attempts + 1);
                    [self.objects addObject:handle];
                    [self next:.22];
                    return;
                }
                [self success:code error:error action:@"读取新对象"];
            }
            [self next:.05];
            return;
        }
        uint32_t expected = U32(data, 8);
        if (expected > 256 * 1024 * 1024) {
            [self completeShot:@"该 RAW 超过直传的 256 MB 上限。" success:NO];
            return;
        }
        [self send:GetObject args:@[handle] data:nil done:^(NSData *raw, uint16_t responded, NSError *failure) {
            if (![self success:responded error:failure action:@"读取 RW2 数据"] || raw.length < 16 ||
                raw.length > 256 * 1024 * 1024 || (expected > 0 && expected != raw.length)) {
                [self completeShot:@"RAW 传输失败或文件长度不符。" success:NO];
                return;
            }
            NSError *writeError = nil;
            NSString *path = [self unusedPathFor:name];
            if (![self commitData:raw toPath:path error:&writeError]) {
                [self completeShot:[NSString stringWithFormat:@"RAW 无法保存 · %@", writeError.localizedDescription] success:NO];
                return;
            }
            [self completeShot:path.lastPathComponent success:YES];
        }];
    }];
}

- (NSString *)unusedPathFor:(NSString *)name {
    NSString *safe = name.lastPathComponent;
    NSString *path = [self.shotFolder stringByAppendingPathComponent:safe];
    if ([NSFileManager.defaultManager fileExistsAtPath:path])
        path = [self.shotFolder stringByAppendingPathComponent:[NSString stringWithFormat:@"%@-%@.RW2", safe.stringByDeletingPathExtension, NSUUID.UUID.UUIDString]];
    return path;
}

- (BOOL)commitData:(NSData *)raw toPath:(NSString *)path error:(NSError **)error {
    NSString *stage = [self.shotFolder stringByAppendingPathComponent:[@".pianguang-" stringByAppendingString:NSUUID.UUID.UUIDString]];
    NSFileManager *files = NSFileManager.defaultManager;
    if (![raw writeToFile:stage options:NSDataWritingWithoutOverwriting error:error]) {
        [files removeItemAtPath:stage error:NULL];
        return NO;
    }
    BOOL moved = [files moveItemAtPath:stage toPath:path error:error];
    if (!moved) [files removeItemAtPath:stage error:NULL];
    return moved;
}

- (void)downloadCameraFile:(ICCameraFile *)file {
    self.finalPath = [self unusedPathFor:file.name];
    self.downloadFolder = [self.shotFolder stringByAppendingPathComponent:[@".pianguang-" stringByAppendingString:NSUUID.UUID.UUIDString]];
    NSError *error = nil;
    if (![NSFileManager.defaultManager createDirectoryAtPath:self.downloadFolder withIntermediateDirectories:NO attributes:nil error:&error]) {
        [self completeShot:error.localizedDescription success:NO];
        return;
    }
    self.saving = YES;
    NSUInteger generation = ++self.downloadGeneration;
    NSURL *folderURL = [NSURL fileURLWithPath:self.downloadFolder isDirectory:YES];
    [self.camera requestDownloadFile:file options:@{ICDownloadsDirectoryURL:folderURL, ICSaveAsFilename:self.finalPath.lastPathComponent,
        ICOverwrite:@NO, ICDeleteAfterSuccessfulDownload:@NO} downloadDelegate:self
        didDownloadSelector:@selector(didDownload:error:options:contextInfo:) contextInfo:nil];
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 45 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{
        if (self.downloadGeneration != generation || !self.saving || !self.shooting) return;
        Report(@"error", @"macOS 下载 RW2 超时，已结束相机会话。");
        [self.camera requestCloseSession];
        exit(2);
    });
}

- (void)didDownload:(ICCameraFile *)file error:(NSError *)error options:(NSDictionary *)options contextInfo:(void *)context {
    dispatch_async(dispatch_get_main_queue(), ^{
        self.saving = NO;
        NSString *name = options[ICSavedFilename] ?: options[ICSaveAsFilename] ?: file.name;
        NSString *staged = [self.downloadFolder stringByAppendingPathComponent:name.lastPathComponent];
        NSFileManager *files = NSFileManager.defaultManager;
        NSDictionary *attrs = [files attributesOfItemAtPath:staged error:NULL];
        NSError *moveError = nil;
        BOOL valid = !error && attrs.fileSize > 0 && (file.fileSize <= 0 || attrs.fileSize == (unsigned long long)file.fileSize);
        BOOL moved = valid && [files moveItemAtPath:staged toPath:self.finalPath error:&moveError];
        [files removeItemAtPath:self.downloadFolder error:NULL];
        if (moved) [self completeShot:self.finalPath.lastPathComponent success:YES];
        else [self completeShot:[NSString stringWithFormat:@"macOS 下载 RW2 失败 · %@",
                                (error ?: moveError).localizedDescription ?: @"文件长度不符"] success:NO];
    });
}

- (void)completeShot:(NSString *)message success:(BOOL)success {
    self.shooting = NO;
    self.shotDeadline = nil;
    Report(success ? (self.focusShot ? @"focus-saved" : @"saved") : @"shot-error", message);
    if (self.oldTarget) [self restoreTarget]; else [self next:.1];
}

- (void)stop {
    if (self.closing) return;
    self.closing = YES;
    [self tick];
    dispatch_after(dispatch_time(DISPATCH_TIME_NOW, 8 * NSEC_PER_SEC), dispatch_get_main_queue(), ^{ exit(0); });
}

- (void)deviceBrowser:(ICDeviceBrowser *)browser didRemoveDevice:(ICDevice *)device moreGoing:(BOOL)more {
    if (device == self.camera) { Report(@"error", @"USB 相机已断开"); exit(2); }
}
- (void)didRemoveDevice:(ICDevice *)device {
    if (device == self.camera) { Report(@"error", @"相机会话断开"); exit(2); }
}
- (void)device:(ICDevice *)device didCloseSessionWithError:(NSError *)error {
    if (!self.closing) Report(@"error", @"macOS 关闭了相机会话");
    exit(error || !self.closing ? 2 : 0);
}
- (void)deviceDidBecomeReadyWithCompleteContentCatalog:(ICCameraDevice *)device {
    self.catalogReady = YES;
}
- (void)cameraDevice:(ICCameraDevice *)camera didReceivePTPEvent:(NSData *)event {
    dispatch_async(dispatch_get_main_queue(), ^{
        if (!self.shooting || !self.shotDeadline || event.length < 16 || U16(event, 4) != 4) return;
        uint16_t code = U16(event, 6);
        NSNumber *handle = @(U32(event, 12));
        if (handle.unsignedIntValue == 0) return;
        if (code == 0xc101 && ![self.acknowledged containsObject:handle]) {
            [self.eventInfo addObject:handle];
            [self.acknowledged addObject:handle];
        } else if ((code == 0xc108 || code == 0xc109 || code == 0x4002) && ![self.acceptedObjects containsObject:handle]) {
            [self.objects addObject:handle];
            [self.acceptedObjects addObject:handle];
        }
    });
}
- (void)cameraDevice:(ICCameraDevice *)camera didAddItems:(NSArray<ICCameraItem *> *)items {
    if (!self.catalogReady || !self.shooting || !self.shotDeadline) return;
    for (ICCameraItem *item in items) {
        if (![item isKindOfClass:ICCameraFile.class] || ![item.name.pathExtension.lowercaseString isEqualToString:@"rw2"]) continue;
        NSNumber *handle = @(item.ptpObjectHandle);
        self.files[handle] = (ICCameraFile *)item;
        if (![self.acceptedObjects containsObject:handle]) {
            [self.objects addObject:handle];
            [self.acceptedObjects addObject:handle];
        }
    }
}
- (void)cameraDevice:(ICCameraDevice *)camera didRemoveItems:(NSArray<ICCameraItem *> *)items {}
- (void)cameraDevice:(ICCameraDevice *)camera didRenameItems:(NSArray<ICCameraItem *> *)items {}
- (void)cameraDevice:(ICCameraDevice *)camera didReceiveThumbnail:(CGImageRef)x forItem:(ICCameraItem *)item error:(NSError *)error {}
- (void)cameraDevice:(ICCameraDevice *)camera didReceiveMetadata:(NSDictionary *)x forItem:(ICCameraItem *)item error:(NSError *)error {}
- (void)cameraDeviceDidChangeCapability:(ICCameraDevice *)camera {}
- (void)cameraDeviceDidRemoveAccessRestriction:(ICDevice *)device {}
- (void)cameraDeviceDidEnableAccessRestriction:(ICDevice *)device { Report(@"warning", @"macOS 限制了相机访问，请检查附件授权。"); }
@end

int main(int argc, const char **argv) {
    @autoreleasepool {
        if (argc == 2 && strcmp(argv[1], "--self-test") == 0) {
            const uint8_t expected[] = {16,0,0,0,1,0,0x12,0x94,0x2b,0,0,0,0x10,0,0,0x0d};
            const uint8_t wrapped[] = {0,0,0xff,0xd8,0xff,0xe0,0,0xff,0xd9,0};
            NSData *jpeg = Jpeg([NSData dataWithBytes:wrapped length:sizeof(wrapped)]);
            if (![Command(LiveControl, 43, @[@(StartLive)]) isEqualToData:[NSData dataWithBytes:expected length:sizeof(expected)]]
                || jpeg.length != 7 || Jpeg([NSData dataWithBytes:wrapped length:5]) != nil) return 1;
            const uint8_t formats[] = {
                0x12,0,0x80,0x0d, 0x1c,0,0,0, 3,0,8,0,
                0xe0,1,0x80,2, 0x20,0,30,0,
                0xd0,2,0xc0,3, 0x5e,1,30,0,
                0xc0,3,0,5, 0xbc,2,30,0 };
            NSData *list = [NSData dataWithBytes:formats length:sizeof(formats)];
            NSData *best = LargestLiveFormat(AvailableFormats(list));
            NSData *wire = EncodeLiveFormat(best);
            if (U16(best, 2) != 1280 || U16(best, 0) != 960 || U16(best, 4) != 700 ||
                ![CurrentFormat(wire) isEqualToData:best] ||
                AvailableFormats([list subdataWithRange:NSMakeRange(0, list.length - 1)]).count != 0) return 1;
            Report(@"result", @"PTP 数据包、最高画质选择、原画质恢复参数和 JPEG 边界测试通过");
            return 0;
        }
        if (argc != 3 && (argc != 4 || strcmp(argv[3], "--camera-default") != 0)) return 64;
        LumixCamera *camera = [LumixCamera new];
        camera.folder = [NSString stringWithUTF8String:argv[1]];
        camera.imagePath = [NSString stringWithUTF8String:argv[2]];
        camera.cameraDefaultQuality = argc == 4;
        [camera start];
        dispatch_async(dispatch_get_global_queue(QOS_CLASS_USER_INITIATED, 0), ^{
            char line[64];
            while (fgets(line, sizeof(line), stdin)) {
                BOOL focus = strcmp(line, "capture-focus\n") == 0;
                if (focus || strcmp(line, "capture\n") == 0) {
                    dispatch_async(dispatch_get_main_queue(), ^{
                        if (camera.open && !camera.closing && !camera.shooting && !camera.queuedShot && !camera.oldTarget) {
                            camera.queuedShot = YES;
                            camera.queuedFocusShot = focus;
                            [camera tick];
                        } else Report(@"shot-error", @"相机尚未就绪或上一张还未处理。");
                    });
                } else if (strcmp(line, "stop\n") == 0) break;
            }
            dispatch_async(dispatch_get_main_queue(), ^{ [camera stop]; });
        });
        [NSRunLoop.mainRunLoop run];
    }
    return 1;
}
