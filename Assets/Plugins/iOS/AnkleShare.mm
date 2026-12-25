#import <UIKit/UIKit.h>
extern UIViewController *UnityGetGLViewController();
extern "C" void ARShare(const char *path) {
    NSString *folder = [NSString stringWithUTF8String:path];
    dispatch_async(dispatch_get_main_queue(), ^{
        NSMutableArray *items = [NSMutableArray array];
        for (NSString *name in @[@"samples.csv", @"events.csv", @"event_sensor_refs.csv", @"clock.json",
                                 @"metadata.json", @"status.json", @"summary.csv", @"extrema.csv",
                                 @"connections.json", @"end.json"]) {
            NSURL *url = [NSURL fileURLWithPath:[folder stringByAppendingPathComponent:name]];
            if ([[NSFileManager defaultManager] fileExistsAtPath:url.path]) [items addObject:url];
        }
        UIViewController *root = UnityGetGLViewController();
        UIActivityViewController *share = [[UIActivityViewController alloc] initWithActivityItems:items applicationActivities:nil];
        share.popoverPresentationController.sourceView = root.view;
        share.popoverPresentationController.sourceRect = CGRectMake(root.view.bounds.size.width/2, root.view.bounds.size.height/2, 1, 1);
        [root presentViewController:share animated:YES completion:nil];
    });
}
