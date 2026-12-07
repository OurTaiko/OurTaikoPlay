// What iOS itself recorded of the game stopping or crashing, through MetricKit (iOS 14).
// When the main thread hangs, the system samples it and later hands the application a diagnostic
// with the call stack; the same for a crash. Each payload is written as it comes, as JSON, beside
// the game's log files (Logs/metrickit-<time>-<n>.json), so a player who sends their logs sends the
// stack of a freeze too: nothing else can say where a stopped main thread was. iOS delivers a
// diagnostic at the next launch or within a day; nothing is sent anywhere from here.

#import <Foundation/Foundation.h>
#import <MetricKit/MetricKit.h>

API_AVAILABLE(ios(14.0))
@interface OurTaikoDiagnosticSubscriber : NSObject <MXMetricManagerSubscriber>
@property (copy, nonatomic) NSString *folder;
@end

@implementation OurTaikoDiagnosticSubscriber
- (void)didReceiveMetricPayloads:(NSArray<MXMetricPayload *> *)payloads
{
    (void)payloads; // Daily metrics are not kept.
}

- (void)didReceiveDiagnosticPayloads:(NSArray<MXDiagnosticPayload *> *)payloads
{
    NSDateFormatter *format = [NSDateFormatter new];
    format.locale = [NSLocale localeWithLocaleIdentifier:@"en_US_POSIX"];
    format.dateFormat = @"yyyyMMdd-HHmmss";
    NSString *stamp = [format stringFromDate:[NSDate date]];
    NSUInteger index = 0;
    for (MXDiagnosticPayload *payload in payloads)
    {
        NSString *name = [NSString stringWithFormat:@"metrickit-%@-%lu.json", stamp, (unsigned long)index++];
        [[payload JSONRepresentation] writeToFile:[self.folder stringByAppendingPathComponent:name] atomically:YES];
    }
}
@end

extern "C"
{
    // Starts receiving diagnostics into `folder` (which exists). Once; later calls do nothing.
    void OurTaikoDiagnostics_Start(const char *folder)
    {
        if (folder == nullptr) return;
        if (@available(iOS 14.0, *))
        {
            static OurTaikoDiagnosticSubscriber *subscriber = nil;
            if (subscriber != nil) return;
            subscriber = [OurTaikoDiagnosticSubscriber new];
            subscriber.folder = [NSString stringWithUTF8String:folder];
            [[MXMetricManager sharedManager] addSubscriber:subscriber];
        }
    }
}
