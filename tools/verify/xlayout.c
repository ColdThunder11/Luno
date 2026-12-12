/* Prints the sizes and offsets of the Xlib structures Luno.Linux declares, as
   the C compiler makes them on this platform (64-bit Unix). The layout test of
   Luno.Linux.Tests compiles and runs this where a C compiler and the X11
   headers are installed, and reads the values from here:

       cc -o /tmp/xlayout tools/verify/xlayout.c && /tmp/xlayout

   A structure whose header this platform lacks is left out, and the layout
   test keeps its recorded value for it. */

#include <stddef.h>
#include <stdio.h>
#include <poll.h>
#include <X11/Xlib.h>
#include <X11/Xutil.h>
#if __has_include(<X11/extensions/XShm.h>)
#include <X11/extensions/XShm.h>
#define HAVE_SHM 1
#endif

#define SIZE(type) printf("sizeof %s = %zu\n", #type, sizeof(type))
#define OFFSET(type, field) printf("%s.%s = %zu\n", #type, #field, offsetof(type, field))

int main(void)
{
    printf("sizeof long = %zu, sizeof void* = %zu\n", sizeof(long), sizeof(void *));
    SIZE(XEvent);
    SIZE(XKeyEvent);
    SIZE(XErrorEvent);
    SIZE(XSetWindowAttributes);
    SIZE(XWindowAttributes);
    SIZE(XTextProperty);
    SIZE(XSizeHints);
    SIZE(XWMHints);
    SIZE(XClassHint);
    SIZE(XColor);
    SIZE(XPoint);
    SIZE(XImage);
    SIZE(struct pollfd);
#ifdef HAVE_SHM
    SIZE(XShmSegmentInfo);
#endif

    OFFSET(XAnyEvent, type);
    OFFSET(XAnyEvent, serial);
    OFFSET(XAnyEvent, send_event);
    OFFSET(XAnyEvent, display);
    OFFSET(XAnyEvent, window);
    OFFSET(XKeyEvent, type);
    OFFSET(XKeyEvent, serial);
    OFFSET(XKeyEvent, send_event);
    OFFSET(XKeyEvent, display);
    OFFSET(XKeyEvent, window);
    OFFSET(XKeyEvent, root);
    OFFSET(XKeyEvent, subwindow);
    OFFSET(XKeyEvent, time);
    OFFSET(XKeyEvent, x);
    OFFSET(XKeyEvent, y);
    OFFSET(XKeyEvent, x_root);
    OFFSET(XKeyEvent, y_root);
    OFFSET(XKeyEvent, state);
    OFFSET(XKeyEvent, keycode);
    OFFSET(XKeyEvent, same_screen);
    OFFSET(XMotionEvent, is_hint);
    OFFSET(XCrossingEvent, mode);
    OFFSET(XCrossingEvent, detail);
    OFFSET(XCrossingEvent, same_screen);
    OFFSET(XCrossingEvent, focus);
    OFFSET(XCrossingEvent, state);
    OFFSET(XFocusChangeEvent, mode);
    OFFSET(XFocusChangeEvent, detail);
    OFFSET(XExposeEvent, width);
    OFFSET(XExposeEvent, height);
    OFFSET(XExposeEvent, count);
    OFFSET(XConfigureEvent, event);
    OFFSET(XConfigureEvent, window);
    OFFSET(XConfigureEvent, above);
    OFFSET(XConfigureEvent, x);
    OFFSET(XConfigureEvent, y);
    OFFSET(XConfigureEvent, width);
    OFFSET(XConfigureEvent, height);
    OFFSET(XConfigureEvent, border_width);
    OFFSET(XConfigureEvent, override_redirect);
    OFFSET(XUnmapEvent, event);
    OFFSET(XUnmapEvent, window);
    OFFSET(XUnmapEvent, from_configure);
    OFFSET(XPropertyEvent, atom);
    OFFSET(XPropertyEvent, time);
    OFFSET(XPropertyEvent, state);
    OFFSET(XSelectionClearEvent, selection);
    OFFSET(XSelectionRequestEvent, owner);
    OFFSET(XSelectionRequestEvent, requestor);
    OFFSET(XSelectionRequestEvent, selection);
    OFFSET(XSelectionRequestEvent, target);
    OFFSET(XSelectionRequestEvent, property);
    OFFSET(XSelectionRequestEvent, time);
    OFFSET(XSelectionEvent, requestor);
    OFFSET(XSelectionEvent, selection);
    OFFSET(XSelectionEvent, target);
    OFFSET(XSelectionEvent, property);
    OFFSET(XSelectionEvent, time);
    OFFSET(XClientMessageEvent, message_type);
    OFFSET(XClientMessageEvent, format);
    OFFSET(XClientMessageEvent, data.b);
    OFFSET(XClientMessageEvent, data.s);
    OFFSET(XClientMessageEvent, data.l);
    OFFSET(XClientMessageEvent, data.l[1]);
    OFFSET(XClientMessageEvent, data.l[2]);
    OFFSET(XClientMessageEvent, data.l[3]);
    OFFSET(XClientMessageEvent, data.l[4]);
    OFFSET(XMappingEvent, request);
    OFFSET(XErrorEvent, type);
    OFFSET(XErrorEvent, display);
    OFFSET(XErrorEvent, resourceid);
    OFFSET(XErrorEvent, serial);
    OFFSET(XErrorEvent, error_code);
    OFFSET(XErrorEvent, request_code);
    OFFSET(XErrorEvent, minor_code);

    OFFSET(XSetWindowAttributes, background_pixmap);
    OFFSET(XSetWindowAttributes, background_pixel);
    OFFSET(XSetWindowAttributes, border_pixmap);
    OFFSET(XSetWindowAttributes, border_pixel);
    OFFSET(XSetWindowAttributes, bit_gravity);
    OFFSET(XSetWindowAttributes, win_gravity);
    OFFSET(XSetWindowAttributes, backing_store);
    OFFSET(XSetWindowAttributes, backing_planes);
    OFFSET(XSetWindowAttributes, backing_pixel);
    OFFSET(XSetWindowAttributes, save_under);
    OFFSET(XSetWindowAttributes, event_mask);
    OFFSET(XSetWindowAttributes, do_not_propagate_mask);
    OFFSET(XSetWindowAttributes, override_redirect);
    OFFSET(XSetWindowAttributes, colormap);
    OFFSET(XSetWindowAttributes, cursor);

    OFFSET(XWindowAttributes, x);
    OFFSET(XWindowAttributes, y);
    OFFSET(XWindowAttributes, width);
    OFFSET(XWindowAttributes, height);
    OFFSET(XWindowAttributes, border_width);
    OFFSET(XWindowAttributes, depth);
    OFFSET(XWindowAttributes, visual);
    OFFSET(XWindowAttributes, root);
    OFFSET(XWindowAttributes, class);
    OFFSET(XWindowAttributes, backing_planes);
    OFFSET(XWindowAttributes, backing_pixel);
    OFFSET(XWindowAttributes, colormap);
    OFFSET(XWindowAttributes, map_installed);
    OFFSET(XWindowAttributes, map_state);
    OFFSET(XWindowAttributes, override_redirect);

    OFFSET(XTextProperty, value);
    OFFSET(XTextProperty, encoding);
    OFFSET(XTextProperty, format);
    OFFSET(XTextProperty, nitems);
    OFFSET(XSizeHints, flags);
    OFFSET(XSizeHints, x);
    OFFSET(XSizeHints, y);
    OFFSET(XSizeHints, width);
    OFFSET(XSizeHints, height);
    OFFSET(XSizeHints, min_width);
    OFFSET(XSizeHints, min_height);
    OFFSET(XSizeHints, max_width);
    OFFSET(XSizeHints, max_height);
    OFFSET(XSizeHints, base_width);
    OFFSET(XSizeHints, base_height);
    OFFSET(XSizeHints, win_gravity);
    OFFSET(XWMHints, flags);
    OFFSET(XWMHints, input);
    OFFSET(XWMHints, initial_state);
    OFFSET(XClassHint, res_name);
    OFFSET(XClassHint, res_class);
    OFFSET(XColor, pixel);
    OFFSET(XColor, red);
    OFFSET(XColor, green);
    OFFSET(XColor, blue);
    OFFSET(XPoint, x);
    OFFSET(XPoint, y);
    OFFSET(XImage, width);
    OFFSET(XImage, height);
    OFFSET(XImage, format);
    OFFSET(XImage, data);
    OFFSET(XImage, byte_order);
    OFFSET(XImage, depth);
    OFFSET(XImage, bytes_per_line);
    OFFSET(XImage, bits_per_pixel);
    OFFSET(XImage, obdata);
    OFFSET(XImage, f);
    OFFSET(XImage, f.destroy_image);
    OFFSET(struct pollfd, fd);
    OFFSET(struct pollfd, events);
    OFFSET(struct pollfd, revents);
#ifdef HAVE_SHM
    OFFSET(XShmSegmentInfo, shmseg);
    OFFSET(XShmSegmentInfo, shmid);
    OFFSET(XShmSegmentInfo, shmaddr);
    OFFSET(XShmSegmentInfo, readOnly);
#endif
    return 0;
}
