// Native QtCar owns every window, popup, and foreground decision.
#include "qtcar_window.h"
#include "qtcar_inputs.h"
#include "vehicle_link.h"
#include "layout_policy.h"
#include "driver_alerts.h"
#include <QtCore/QBasicTimer>
#include <QtCore/QCoreApplication>
#include <QtCore/QElapsedTimer>
#include <QtCore/QPointer>
#include <QtCore/QSharedPointer>
#include <QtCore/QSocketNotifier>
#include <QtCore/QTimerEvent>
#include <QtCore/QVariant>
#include <X11/Xatom.h>
#include <X11/Xlib.h>
#include "layout_preferences.h"
#include "qtcar_touch.h"
#include <cstdio>

class AppLauncherInfo;
class CenterDisplay : public DisplayView {
public:
    enum DismissBehavior : int { Standard = 7 };
    void addLauncherToBars(QSharedPointer<AppLauncherInfo>);
    void maximizeAppWindow(const QString &, bool);
};
class AppView;
class AppViewManagerCoriander {
public:
    AppWindow *getAppWindow(const QString &);
    AppView *appByName(const QString &);
    AppView *activeApp();
    bool currentAppExpanded();
    void dismissApp(const QString &);
    void selectApp(const QString &);
};
class AppLauncherInfo {
public:
    static QSharedPointer<AppLauncherInfo> makeApp(AppView *, CenterDisplay::DismissBehavior);
    void setIconFilepath(const QString &);
};
class AppLauncher {
public:
    bool isOpen() const;
    QSharedPointer<const AppLauncherInfo> getLauncherInfo(const QString &);
    void setLauncherAvailable(const QString &);
    void updateVisibleIcons();
};
class PopupView {
public:
    bool isPopupActive();
};
class PRNDSidePanel : public DisplayView {
public:
    static PRNDSidePanel *getPRNDSlidePanel();
};
class PrimaryCardContainer : public DisplayView {
public:
    bool voiceCardsVisible();
};
class StatusBarView : public DisplayView {};
extern CenterDisplay *theCenterDisplay;
extern AppViewManagerCoriander *theAppViewManager;
extern StatusBarView *theStatusBar;

// Same read-only display value used by the QEMU adapter. No gear requests.
class ShiftStateDataValueDataHolder;
template<class T> class TypedDataValue {
public:
    QVariant variant() const;
};
extern TypedDataValue<ShiftStateDataValueDataHolder> VAPI_shiftState;
namespace VehicleUtils {
    bool isGearValid();
    bool isGearReverse();
}

namespace {
using namespace allplay;
constexpr char blindSpotShowing[] = "GUI_blindspotCameraShowing";
constexpr char parkAssistActive[] = "GUI_parkAssistActive";

int integerValue(const char *key) {
    const auto value = readQtCarValue(key);
    if (value.userType() == qMetaTypeId<bool>()) return int(value.toBool());
    return value.userType() == qMetaTypeId<int>() ? value.toInt() : -1;
}

Gear currentGear() {
    if (!VehicleUtils::isGearValid()) return Gear::Unknown;
    if (VehicleUtils::isGearReverse()) return Gear::Reverse;
    bool ok = false;
    const int value = VAPI_shiftState.variant().toInt(&ok);
    if (!ok) return Gear::Unknown;
    switch (value) {
    case 1: return Gear::Park;
    case 2: return Gear::Reverse;
    case 3: return Gear::Neutral;
    case 4: return Gear::Drive;
    default: return Gear::Unknown;
    }
}

class LayoutController final : public QObject {
    const QString name = QString::fromAscii("CarPlay");
    QPointer<QObject> window, center, launcher;
    QPointer<QObject> contentObject;
    DisplayView *contentView = nullptr;
    QPointer<QObject> camera;
    QList<QPointer<QObject>> blockers;
    bool watchingCamera = false, cameraVisible = false;
    long long cameraLastActive = 0;
    // Native maximize hides the status row in Park. Both gears use only
    // the space between the host's status bar and bottom dock.
    bool presented = false, narrowFilled = false, recheckLayers = false;
    long long narrowRetryAfter = -1;
    QPointer<QObject> cluster, cards, cardLayer, cardBelow, cardAbove;
    QRect cardFrame;
    QSize restoreSize;
    QPointer<QObject> statusBarRoot;
    bool statusBarHidden = false, statusTreeLogged = false;
    bool statusBarFrameSaved = false, statusBarClipped = false;
    QRect statusBarFrame;
    QPointer<QObject> passengerAirbag;
    QPointer<QObject> passengerAirbagContainer;
    bool passengerAirbagHidden = false, passengerAirbagWasVisible = false;
    bool passengerAirbagContainerHidden = false, passengerAirbagContainerWasVisible = false;
    bool narrowRaised = false;
    int lastRaiseLog = -1;
    LayoutPolicy policy;
    const VehicleLink &inputs;
    GearStripTimeout gearStrip;
    QtCarTouch touch;
    bool hadForeground = false;
    QElapsedTimer clock;
    static constexpr int launcherCheckMs = 5000;
    qint64 nextLauncherCheck = launcherCheckMs;
    QBasicTimer refresh;
    QBasicTimer slide;
    bool sliding = false, slideToFull = false;
    QRect slideFrom, slideTo, slideApplied;
    qint64 slideStart = 0;
    static constexpr int slideMs = 300;
    QSocketNotifier *requestNotifier = nullptr;
    bool requestPending = false, preferencesChanged = false;
    bool applying = false, refreshAfterApply = false;
    Display *d = nullptr;
    Atom request, layout, lastLayout, restoreSettings;
    QSize publishedSize;
    unsigned publishedFlags = 0;
    unsigned assistReturn = 0;
    long long lastLayerChange = -1;

    AppWindow *appWindow() const { return reinterpret_cast<AppWindow *>(window.data()); }
    DisplayView *content() const { return contentObject ? contentView : nullptr; }
    QSize contentSize() const {
        if ((presented || narrowFilled) && content()) {
            const QSize size = content()->size();
            if (size.width() > 0 && size.height() > 0) return size;
        }
        return appWindow()->contentRect().size();
    }

    void readPreferences() {
        preferencesChanged = false;
        const auto settings = allplay_read_restore(d, restoreSettings);
        policy.configureRestore(settings.enabled, settings.seconds);
    }

    // The X server outlives a QtCar restart. Keep the last width separate
    // from the transient viewer layout and the viewer's preferences.
    void saveLayout() {
        const unsigned long value = unsigned(policy.savedLayout());
        XChangeProperty(d, DefaultRootWindow(d), lastLayout, XA_CARDINAL, 32, PropModeReplace,
                        reinterpret_cast<const unsigned char *>(&value), 1);
        XFlush(d);
    }

    QObject *findLauncher() const {
        QObject *found = nullptr;
        for (auto *child : center->children()) {
            if (!child->inherits("AppLauncher")) continue;
            // Wait for the old launcher to go away during a panel replacement.
            if (found) return nullptr;
            found = child;
        }
        return found;
    }

    void checkLauncher() {
        const auto now = clock.elapsed();
        if (now < nextLauncherCheck) return;
        nextLauncherCheck = now + launcherCheckMs;
        if (center.data() != reinterpret_cast<QObject *>(theCenterDisplay)) return;
        launcher = findLauncher();
        if (!launcher) return;
        auto *bar = reinterpret_cast<AppLauncher *>(launcher.data());
        // An unpinned or temporarily hidden app still has a launcher entry.
        // Respect the host's visibility policy and the driver's favorites.
        if (!bar->getLauncherInfo(name).isNull() || integerValue(qtcar_display::ready) != 1 ||
            readQtCarValue("GUI_barAppsCustomizing").toBool()) return;
        auto *view = theAppViewManager->appByName(name);
        if (!view || theAppViewManager->getAppWindow(name) != appWindow()) return;

        // Reuse only the current window. Never create a second view or run
        // discovery here. Host callbacks can destroy this controller.
        QPointer<QObject> guard(this);
        const auto stillCurrent = [&] {
            return guard && window && center && launcher &&
                center.data() == reinterpret_cast<QObject *>(theCenterDisplay) &&
                theAppViewManager && theAppViewManager->appByName(name) == view &&
                theAppViewManager->getAppWindow(name) == appWindow();
        };
        auto info = AppLauncherInfo::makeApp(view, CenterDisplay::Standard);
        if (info.isNull() || !stillCurrent()) return;
        info->setIconFilepath(QString::fromLatin1("/usr/car/UI/apps/AllPlayView/allplay.png"));
        if (!stillCurrent() || !bar->getLauncherInfo(name).isNull()) return;
        theCenterDisplay->addLauncherToBars(info);
        if (!stillCurrent()) return;
        const auto entry = bar->getLauncherInfo(name);
        if (entry.isNull()) {
            nextLauncherCheck = now + 30000;
            std::fputs("CarPlay: launcher entry still missing, retry in 30s\n", stderr);
            return;
        }
        // A newly created entry starts unavailable. Only enable our own
        // addition, never an existing entry or a replacement made by QtCar.
        if (entry.data() != info.data()) return;
        bar->setLauncherAvailable(name);
        if (!stillCurrent() || bar->getLauncherInfo(name).data() != info.data()) return;
        bar->updateVisibleIcons();
        std::fputs("CarPlay: restored missing launcher entry\n", stderr);
    }

    bool bind() {
        // LoadPlugin precedes addAppView. Wait for the registered instance,
        // without attempting to discover or register the app again.
        if (!theCenterDisplay || !theAppViewManager) return false;
        auto *view = reinterpret_cast<QObject *>(theAppViewManager->appByName(name));
        if (!view || theAppViewManager->getAppWindow(name) != appWindow()) return false;
        center = reinterpret_cast<QObject *>(theCenterDisplay);
        launcher = findLauncher();
        if (!observe(center, "popupWillShow(PopupView*)", 0) || !(d = XOpenDisplay(nullptr))) {
            std::fputs("CarPlay: native layout unavailable\n", stderr);
            deleteLater();
            return false;
        }
        request = XInternAtom(d, ALLPLAY_REQUEST_ATOM, False);
        layout = XInternAtom(d, ALLPLAY_LAYOUT_ATOM, False);
        lastLayout = XInternAtom(d, ALLPLAY_LAST_LAYOUT_ATOM, False);
        restoreSettings = XInternAtom(d, ALLPLAY_RESTORE_ATOM, False);
        XSelectInput(d, DefaultRootWindow(d), PropertyChangeMask);
        readPreferences();
        unsigned long saved;
        if (allplay_read_cardinals(d, lastLayout, &saved, 1) &&
            (saved == unsigned(Layout::Right) || saved == unsigned(Layout::Full)))
            policy.resumeLayout(Layout(saved));
        XDeleteProperty(d, DefaultRootWindow(d), request);
        requestNotifier = new QSocketNotifier(ConnectionNumber(d), QSocketNotifier::Read, this);
        if (!observe(requestNotifier, "activated(int)", 6)) {
            delete requestNotifier;
            requestNotifier = nullptr;
            std::fputs("CarPlay: layout requests using timer fallback\n", stderr);
        }
        const bool observed = observe(view, "appStateChanged(State)", 2);
        std::fprintf(stderr, "CarPlay: layout controller ready, window signals=%d\n", observed);
        // Both side cameras use BlindSpotOverlayView, outside the popup
        // stack. Observe actual visibility, including changes of side.
        auto *showing = findQtCarValue(blindSpotShowing);
        const bool watchingSide = showing && observe(showing, "boolValueChanged(BoolDataValue*)",
                                                     2, Qt::AutoConnection);
        std::fprintf(stderr, "CarPlay: blind spot visibility signal=%d\n", watchingSide);
        // CarParkView owns this flag. The feature enablement and chime
        // settings can remain on even when no distance warning is visible.
        auto *assist = findQtCarValue(parkAssistActive);
        const bool watchingAssist = assist && observe(assist, "boolValueChanged(BoolDataValue*)",
                                                       2, Qt::AutoConnection);
        std::fprintf(stderr, "CarPlay: park assist signal=%d\n", watchingAssist);
        // Both the GUI booleans and vehicle enums emit the base signal.
        // Coalesce on the Qt thread and keep the 100 ms poll as fallback.
        unsigned watched = 0;
        for (const char *key : driver_alerts::watched) {
            auto *value = findQtCarValue(key);
            if (value && observe(value, "valueChanged(DataValue*)", 2, Qt::AutoConnection))
                ++watched;
            else
                std::fprintf(stderr, "CarPlay: polling driver alert %s\n", key);
        }
        std::fprintf(stderr, "CarPlay: driver alert signals=%u\n", watched);
        for (const char *key : qtcar_display::watched) {
            auto *value = findQtCarValue(key);
            if (!value || !observe(value, "valueChanged(DataValue*)", 2, Qt::AutoConnection))
                std::fprintf(stderr, "CarPlay: polling display state %s\n", key);
        }
        // The profile dropdown and climate sheet are native views, not
        // PopupView instances. Let QtCar keep their gestures and stacking.
        const bool menus = observe(center, "disclosureAreaChanged(QRect)", 7);
        auto *hvac = findQtCarValue("GUI_hvacPopupActive");
        const bool climate = hvac && hvac->inherits("BoolDataValue") &&
            observe(hvac, "boolValueChanged(BoolDataValue*)", 7, Qt::AutoConnection);
        std::fprintf(stderr, "CarPlay: native panels menu=%d climate=%d\n", menus, climate);
        if (contentObject && observe(contentObject, "touched(DisplayView*,QPoint)", 3) &&
            observe(contentObject, "dragged(DisplayView*,QSize)", 4) &&
            observe(contentObject, "released(DisplayView*)", 4) &&
            observe(contentObject, "touchCanceled(DisplayView*)", 5))
            touch.bind(d, content());
        std::fprintf(stderr, "CarPlay: native touch slots=%d\n", touch.enabled() ? 2 : 1);
        return true;
    }

    // Qt 4 direct connections by method index, as in the 6.5 adapter.
    bool observe(QObject *obj, const char *signal, int slot,
                 Qt::ConnectionType connection = Qt::DirectConnection) {
        int index = obj->metaObject()->indexOfSignal(signal);
        return index >= 0 && QMetaObject::connect(obj, index, this,
            QObject::staticMetaObject.methodCount() + slot, connection, nullptr);
    }

    WindowState state() const {
        WindowState s;
        auto *active = theAppViewManager->activeApp();
        s.active = active && active == theAppViewManager->appByName(name);
        s.settled = s.active && theAppViewManager->currentAppExpanded();
        s.otherApp = active && !s.active;
        s.screen = qtcar_display::state(integerValue);
        s.connected = inputs.session() && inputs.linked();
        s.covered = s.screen == ScreenState::Inactive || !blockers.isEmpty() ||
            (launcher && reinterpret_cast<AppLauncher *>(launcher.data())->isOpen()) ||
            // The climate sheet and seat panel are separate native layers
            // below the popup layer that hosts full/half CarPlay. Give the
            // foreground back to QtCar while they are open so they sit on top.
            readQtCarValue("GUI_hvacPopupActive").toBool();
        s.allowed = appWindow()->appIsAllowed();
        s.parkAssist = readQtCarValue(parkAssistActive).toBool();
        s.driverAlert = driver_alerts::active(integerValue);
        // The center display decides whether to accept a native request.
        // Reflect only the width actually granted to the content view.
        s.wide = contentSize().width() > 1180;
        s.presented = presented;
        s.gear = currentGear();
        return s;
    }

    static DisplayView *nativeView(const QPointer<QObject> &object) {
        return reinterpret_cast<DisplayView *>(object.data());
    }

    static bool isVoiceCard(QObject *child) {
        return child->inherits("VoiceRecCard") || child->inherits("WakeWordCard") ||
               child->inherits("CarAssist::CarAssistCard");
    }

    void restoreCards() {
        auto *layer = nativeView(cardLayer);
        auto *parent = nativeView(cluster);
        auto *stack = nativeView(cards);
        cardLayer = nullptr;
        // QtCar can remove or replace the whole cluster during a transition.
        // Only undo the specific move made by this controller.
        if (!layer || !parent || !stack || parent->parentView() != layer ||
            stack->parentView() != layer) return;
        stack->changeParent(parent);
        stack->setFrame(cardFrame);
        auto *above = nativeView(cardAbove);
        auto *below = nativeView(cardBelow);
        if (above && above->parentView() == parent) stack->lower(above);
        else if (below && below->parentView() == parent) stack->raise(below);
        std::fputs("CarPlay: voice cards back in cluster\n", stderr);
    }

    void watchCards() {
        if (cards || !cluster) return;
        // A deleted stack may have been floating. Its replacement still
        // belongs to the cluster and needs its own placement snapshot.
        cardLayer = nullptr;
        for (auto *child : cluster->children()) {
            if (!child->inherits("PrimaryCardContainer") ||
                reinterpret_cast<DisplayView *>(child)->parentView() != nativeView(cluster))
                continue;
            cards = child;
            // Act on the next event-loop turn, outside QtCar's card callbacks.
            observe(child, "cardsChanged()", 8);
            observe(child, "cardDidShow(CardView*)", 8);
            observe(child, "cardDidHide(CardView*)", 8);
            for (auto *card : child->children())
                if (isVoiceCard(card)) observe(card, "visibleFlagChanged(DisplayView*)", 8);
            break;
        }
    }

    bool voiceCardShowing() const {
        auto *stack = reinterpret_cast<PrimaryCardContainer *>(cards.data());
        if (stack->voiceCardsVisible()) return true;
        // didHide clears the logical flag before the slide-out finishes.
        for (auto *child : cards->children()) {
            if (!isVoiceCard(child)) continue;
            auto *card = reinterpret_cast<DisplayView *>(child);
            if (card->parentView() == stack && card->isVisible(card)) return true;
        }
        return false;
    }

    void syncVoiceCards() {
        if (!presented || !content() || !cluster) return;
        watchCards(); // The host can create or replace the stack after bind.
        if (!cards) return;
        auto *stack = nativeView(cards);
        auto *parent = nativeView(cluster);
        auto *layer = content()->parentView();
        if (cardLayer && stack->parentView() != nativeView(cardLayer))
            cardLayer = nullptr;
        if (!layer || parent->parentView() != layer || !parent->isVisible(layer) ||
            !voiceCardShowing()) {
            if (cardLayer) restoreCards();
            return;
        }
        if (!cardLayer) {
            if (stack->parentView() != parent) return;
            // Voice cards live inside the cluster. Keep their
            // native animation, child hit targets and pass-through background
            // together. Never lift the vehicle visualization above CarPlay.
            const QRect frame = stack->relativePositionRect(layer);
            cardFrame = stack->relativePositionRect(parent);
            if (!frame.isValid() || !cardFrame.isValid()) return;
            touch.cancel();
            cardBelow = reinterpret_cast<QObject *>(stack->getPreviousSibling());
            cardAbove = reinterpret_cast<QObject *>(stack->getNextSibling());
            cardLayer = reinterpret_cast<QObject *>(layer);
            stack->changeParent(layer);
            stack->setFrame(frame);
            std::fputs("CarPlay: native voice cards over fullscreen\n", stderr);
        }
        // Stay below the native menu, climate sheet and camera layers.
        if (stack->parentView() == layer && content()->getNextSibling() != stack)
            stack->raise(content());
    }

    // Half-screen CarPlay should cover the native status-bar icons that sit to its
    // right (lock, Wi-Fi). They are children of StatusBar, and QtCar still draws
    // children outside a narrowed parent frame, so raise our content above the
    // status bar root inside the same layer. The left 740px status strip remains
    // visible because CarPlay starts at x=740.
    bool raiseContentAboveStatusBar() {
        DisplayView *view = content();
        DisplayView *bar = statusBarRoot
            ? reinterpret_cast<DisplayView *>(statusBarRoot.data())
            : (theStatusBar ? reinterpret_cast<DisplayView *>(theStatusBar) : nullptr);
        int state = 0;
        if (!view || !bar) state = 1;
        else if (view->parentView() != bar->parentView()) state = 2;
        if (state != 0) {
            if (state != lastRaiseLog) {
                lastRaiseLog = state;
                std::fprintf(stderr, "CarPlay: narrow raise skipped state=%d view=%p bar=%p viewParent=%p barParent=%p\n",
                             state, static_cast<void *>(view), static_cast<void *>(bar),
                             view ? static_cast<void *>(view->parentView()) : nullptr,
                             bar ? static_cast<void *>(bar->parentView()) : nullptr);
            }
            return false;
        }
        view->raise(bar);
        if (lastRaiseLog != 3) {
            lastRaiseLog = 3;
            const bool nowAbove = bar->getNextSibling() == view;
            std::fprintf(stderr, "CarPlay: narrow raised content above status bar parent=%p barNextIsContent=%d\n",
                         static_cast<void *>(bar->parentView()), int(nowAbove));
        }
        return bar->getNextSibling() == view;
    }

    // Keep the cluster below CarPlay and native panels and cameras above it.
    bool checkOverlayOrder() {
        if (placeBelowBlindSpot(theCenterDisplay, content())) {
            auto *current = reinterpret_cast<QObject *>(content()->getPreviousSibling());
            if (cluster != current) {
                restoreCards();
                cards = nullptr;
                cluster = current;
            }
            if (narrowFilled) narrowRaised = raiseContentAboveStatusBar();
            return true;
        }
        std::fputs("CarPlay: native layer order unavailable, returning to right window\n", stderr);
        restoreContent();
        policy.presentationFailed();
        return false;
    }

    void traceLayer(const char *event, bool moved) {
        DisplayView *view = content();
        if (!view) return;
        const auto now = clock.elapsed();
        const auto size = view->size();
        auto *parent = view->parentView();
        const auto *stack = nativeView(cluster);
        const char *layer = parent == reinterpret_cast<DisplayView *>(window.data()) ? "app" :
            parent == reinterpret_cast<DisplayView *>(theCenterDisplay) ? "center" :
            stack && parent == stack->parentView() ? "cluster_parent" : "other";
        std::fprintf(stderr, "[CarPlayLayer] host=%s layer=%s size=%dx%d visible=%d "
                     "presented=%d after_move_ms=%lld assist_return=%d\n",
                     event, layer, size.width(), size.height(), int(view->isVisible(view)),
                     int(presented), lastLayerChange < 0 ? -1LL : now - lastLayerChange,
                     int(assistReturn != 0));
        if (moved) lastLayerChange = now;
    }

    void dumpTreeRec(QObject *obj, int depth) {
        if (!obj || depth > 6) return;
        DisplayView *centerView = reinterpret_cast<DisplayView *>(theCenterDisplay);
        for (QObject *c : obj->children()) {
            if (!c->inherits("DisplayView")) continue;
            auto *dv = reinterpret_cast<DisplayView *>(c);
            const QRect r = centerView ? dv->relativePositionRect(centerView) : QRect();
            const bool vis = dv->isVisible(dv);
            if (vis && r.isValid() && r.y() < 220 && r.bottom() > -80 && r.width() > 40)
                std::fprintf(stderr, "CarPlay: top[%d] %s name=%s vis=%d rect=%dx%d+%d+%d\n",
                             depth, c->metaObject()->className(),
                             c->objectName().toLatin1().constData(), int(vis),
                             r.width(), r.height(), r.x(), r.y());
            dumpTreeRec(c, depth + 1);
        }
    }

    void dumpStatusTree() {
        if (statusTreeLogged || !theCenterDisplay) return;
        statusTreeLogged = true;
        DisplayView *centerView = reinterpret_cast<DisplayView *>(theCenterDisplay);
        auto *centerQ = reinterpret_cast<QObject *>(theCenterDisplay);
        std::fprintf(stderr, "CarPlay: statusTree theStatusBar=%p center=%p\n",
                     reinterpret_cast<void *>(theStatusBar), static_cast<void *>(centerView));
        for (QObject *c : centerQ->children()) {
            if (!c->inherits("DisplayView")) continue;
            auto *dv = reinterpret_cast<DisplayView *>(c);
            const QRect r = dv->relativePositionRect(centerView);
            const char *cls = c->metaObject()->className();
            if (strcmp(cls, "StatusBar") == 0 && !statusBarRoot) {
                statusBarRoot = c;
                std::fprintf(stderr, "CarPlay: statusRoot=%p class=%s\n",
                             static_cast<void *>(c), cls);
            }
            std::fprintf(stderr, "CarPlay: centerChild %s name=%s vis=%d rect=%dx%d+%d+%d\n",
                         cls, c->objectName().toLatin1().constData(),
                         int(dv->isVisible(dv)), r.width(), r.height(), r.x(), r.y());
        }
        if (!statusBarRoot && theStatusBar) {
            for (QObject *p = reinterpret_cast<QObject *>(theStatusBar)->parent(); p; p = p->parent()) {
                if (strcmp(p->metaObject()->className(), "StatusBar") == 0) {
                    statusBarRoot = p;
                    std::fprintf(stderr, "CarPlay: statusRoot(parent)=%p\n", static_cast<void *>(p));
                    break;
                }
            }
        }
        dumpTreeRec(centerQ, 0);
    }

    static QObject *findViewByClass(QObject *obj, const char *className, int depth = 0) {
        if (!obj || depth > 6) return nullptr;
        for (QObject *child : obj->children()) {
            if (child->inherits(className)) return child;
            if (QObject *found = findViewByClass(child, className, depth + 1)) return found;
        }
        return nullptr;
    }

    void setPassengerAirbagHidden(bool hide) {
        if (hide) {
            if (!passengerAirbag && center)
                passengerAirbag = findViewByClass(center, "PassengerAirbagStatusView");
            if (!passengerAirbagContainer && passengerAirbag && center) {
                QObject *p = passengerAirbag->parent();
                for (int i = 0; p && i < 5; ++i, p = p->parent()) {
                    if (!p->inherits("DisplayView")) continue;
                    const QRect r = reinterpret_cast<DisplayView *>(p)->relativePositionRect(
                        reinterpret_cast<DisplayView *>(center.data()));
                    if (r.x() >= 1500 && r.width() <= 400 && r.height() <= 120) {
                        passengerAirbagContainer = p;
                        std::fprintf(stderr, "CarPlay: statusLeft airbag container rect=%dx%d+%d+%d\n",
                                     r.width(), r.height(), r.x(), r.y());
                        break;
                    }
                }
            }
            if (passengerAirbagContainer && !passengerAirbagContainerHidden) {
                auto *view = reinterpret_cast<DisplayView *>(passengerAirbagContainer.data());
                passengerAirbagContainerWasVisible = view->isVisible(view);
                if (passengerAirbagContainerWasVisible) view->show(false);
                passengerAirbagContainerHidden = true;
                std::fputs("CarPlay: statusLeft hid passenger airbag container\n", stderr);
            }
            if (passengerAirbag && !passengerAirbagHidden) {
                auto *view = reinterpret_cast<DisplayView *>(passengerAirbag.data());
                passengerAirbagWasVisible = view->isVisible(view);
                if (passengerAirbagWasVisible) view->show(false);
                passengerAirbagHidden = true;
                std::fputs("CarPlay: statusLeft hid passenger airbag\n", stderr);
            }
        } else {
            if (passengerAirbagContainerHidden) {
                if (passengerAirbagContainer && passengerAirbagContainerWasVisible) {
                    auto *view = reinterpret_cast<DisplayView *>(passengerAirbagContainer.data());
                    view->show(true);
                }
                passengerAirbagContainerHidden = false;
                passengerAirbagContainerWasVisible = false;
                std::fputs("CarPlay: statusLeft restored passenger airbag container\n", stderr);
            }
            if (passengerAirbagHidden) {
                if (passengerAirbag && passengerAirbagWasVisible) {
                    auto *view = reinterpret_cast<DisplayView *>(passengerAirbag.data());
                    view->show(true);
                }
                passengerAirbagHidden = false;
                passengerAirbagWasVisible = false;
                std::fputs("CarPlay: statusLeft restored passenger airbag\n", stderr);
            }
        }
    }

    void setStatusBarHidden(bool hidden) {
        dumpStatusTree();
        if (!statusBarRoot && theCenterDisplay) {
            for (QObject *c : reinterpret_cast<QObject *>(theCenterDisplay)->children()) {
                if (strcmp(c->metaObject()->className(), "StatusBar") == 0) {
                    statusBarRoot = c;
                    std::fprintf(stderr, "CarPlay: statusRoot(late)=%p\n", static_cast<void *>(c));
                    break;
                }
            }
        }
        DisplayView *root = statusBarRoot
            ? reinterpret_cast<DisplayView *>(statusBarRoot.data()) : theStatusBar;
        if (!root) return;
        if (hidden && narrowFilled && !presented) {
            if (!statusBarFrameSaved) {
                DisplayView *parentView = root->parentView();
                const QRect r = parentView ? root->relativePositionRect(parentView)
                    : (theCenterDisplay ? root->relativePositionRect(
                        reinterpret_cast<DisplayView *>(theCenterDisplay)) : QRect());
                if (r.isValid() && r.width() > 0 && r.height() > 0) {
                    statusBarFrame = r;
                    statusBarFrameSaved = true;
                    std::fprintf(stderr, "CarPlay: statusLeft saved %dx%d+%d+%d\n",
                                 r.width(), r.height(), r.x(), r.y());
                }
            }
            if (statusBarFrameSaved) {
                const QRect clipped(0, statusBarFrame.y(), 740, statusBarFrame.height());
                DisplayView *parentView = root->parentView();
                const QRect now = parentView ? root->relativePositionRect(parentView)
                    : root->relativePositionRect(reinterpret_cast<DisplayView *>(theCenterDisplay));
                if (now != clipped) root->setFrame(clipped);
            }
            if (!root->isVisible(root)) root->show(true);
            if (!narrowRaised) narrowRaised = raiseContentAboveStatusBar();
            setPassengerAirbagHidden(true);
            if (!statusBarClipped)
                std::fputs("CarPlay: statusLeft enabled width=740\n", stderr);
            statusBarClipped = true;
            statusBarHidden = false;
            return;
        }
        if (statusBarClipped) {
            if (statusBarFrameSaved) root->setFrame(statusBarFrame);
            statusBarClipped = false;
            if (!hidden) setPassengerAirbagHidden(false);
            std::fputs("CarPlay: statusLeft restored\n", stderr);
        }
        if (hidden) {
            setPassengerAirbagHidden(true);
            const bool was = root->isVisible(root);
            if (was) root->show(false);
            if (!statusBarHidden)
                std::fprintf(stderr, "CarPlay: statusHide root=%p class=%s wasVisible=%d nowVisible=%d\n",
                             static_cast<void *>(root),
                             reinterpret_cast<QObject *>(root)->metaObject()->className(),
                             int(was), int(root->isVisible(root)));
            statusBarHidden = true;
        } else {
            setPassengerAirbagHidden(false);
            if (statusBarHidden) {
                root->show(true);
                statusBarHidden = false;
                std::fprintf(stderr, "CarPlay: statusRestore root=%p visible=%d\n",
                             static_cast<void *>(root), int(root->isVisible(root)));
            }
        }
    }

    static double slideEase(double t) {
        if (t <= 0.0) return 0.0;
        if (t >= 1.0) return 1.0;
        if (t < 0.5) return 4.0 * t * t * t;
        const double u = 2.0 - 2.0 * t;
        return 1.0 - u * u * u / 2.0;
    }

    void setContentCenterFrame(const QRect &centerFrame) {
        DisplayView *view = content();
        DisplayView *centerView = reinterpret_cast<DisplayView *>(theCenterDisplay);
        if (!view || !centerView) return;
        QRect local = centerFrame;
        DisplayView *parent = view->parentView();
        if (parent && parent != centerView) {
            const QRect origin = parent->relativePositionRect(centerView);
            if (origin.isValid()) local.translate(-origin.x(), -origin.y());
        }
        view->setFrame(local);
    }

    bool beginSlide(const QRect &toCenter, bool toFull) {
        DisplayView *view = content();
        DisplayView *centerView = reinterpret_cast<DisplayView *>(theCenterDisplay);
        if (!view || !centerView) return false;
        slideFrom = view->relativePositionRect(centerView);
        if (!slideFrom.isValid()) return false;
        slideTo = toCenter;
        slideToFull = toFull;
        slideApplied = slideFrom;
        slideStart = clock.elapsed();
        sliding = true;
        slide.start(16, this);
        std::fprintf(stderr, "CarPlay: zoom start %s from=%dx%d+%d+%d to=%dx%d+%d+%d dur=%dms\n",
                     toFull ? "expand" : "shrink",
                     slideFrom.width(), slideFrom.height(), slideFrom.x(), slideFrom.y(),
                     slideTo.width(), slideTo.height(), slideTo.x(), slideTo.y(), slideMs);
        return true;
    }

    void slideTick() {
        if (!sliding) { slide.stop(); return; }
        const double t = double(clock.elapsed() - slideStart) / slideMs;
        if (t >= 1.0) { finishSlide(); return; }
        const double k = slideEase(t);
        const int x = int(slideFrom.x() + (slideTo.x() - slideFrom.x()) * k + 0.5);
        const int y = int(slideFrom.y() + (slideTo.y() - slideFrom.y()) * k + 0.5);
        const int w = int(slideFrom.width() + (slideTo.width() - slideFrom.width()) * k + 0.5);
        const int h = int(slideFrom.height() + (slideTo.height() - slideFrom.height()) * k + 0.5);
        const QRect r(x, y, w, h);
        if (r != slideApplied) {
            slideApplied = r;
            setContentCenterFrame(r);
        }
    }

    void finishSlide() {
        if (!sliding) return;
        sliding = false;
        slide.stop();
        DisplayView *view = content();
        if (!view) return;
        setContentCenterFrame(slideTo);
        if (slideToFull) {
            presented = true;
            narrowFilled = false;
            setStatusBarHidden(true);
            if (!checkOverlayOrder()) return;
            view->show(true);
            traceLayer("expanded", true);
            std::fputs("CarPlay: full width presented at 0,0 1920x1100\n", stderr);
        } else {
            if (!checkOverlayOrder()) return;
            view->show(true);
            narrowRaised = raiseContentAboveStatusBar();
            traceLayer("narrow_filled", true);
            std::fputs("CarPlay: narrow content presented at 740,0 1180x1100\n", stderr);
        }
        std::fprintf(stderr, "CarPlay: zoom done %s\n", slideToFull ? "expand" : "shrink");
        refreshSoon();
    }

    void presentNarrowContent() {
        DisplayView *view = content();
        if (!view || presented || narrowFilled || clock.elapsed() < narrowRetryAfter) return;
        touch.cancel();
        // Keep the native right-hand window alive for QtCar's lifecycle,
        // but lift its content view to the top edge in the same popup layer
        // used by full width. Hide the native status row in this narrow mode
        // so its gear text does not overlap the phone's own status strip.
        restoreSize = appWindow()->contentRect().size();
        view->changeParent(reinterpret_cast<DisplayView *>(theCenterDisplay));
        view->setFrame(QRect(1920 - 1180, 0, 1180, 1100));
        narrowFilled = true;
        if (!checkOverlayOrder()) {
            narrowRetryAfter = clock.elapsed() + 5000;
            return;
        }
        view->show(true);
        setStatusBarHidden(true);
        traceLayer("narrow_filled", true);
        std::fputs("CarPlay: narrow content presented at 740,0 1180x1100\n", stderr);
        refreshSoon();
    }

    void presentContent() {
        DisplayView *view = content();
        if (!view || presented) return;
        touch.cancel();
        // The content view follows the AppWindow while it is inside it.
        // Remember that narrow size before moving the view to the center
        // display; contentRect() later reflects the presented size.
        if (!narrowFilled) {
            restoreSize = appWindow()->contentRect().size();
            view->changeParent(reinterpret_cast<DisplayView *>(theCenterDisplay));
        }
        narrowFilled = false;
        setStatusBarHidden(true);
        constexpr int top = 0, bottom = 100;
        view->setFrame(QRect(0, top, 1920, 1200 - top - bottom));
        presented = true;
        if (!checkOverlayOrder()) return;
        // The previous AppWindow can finish hiding while being detached.
        // Restore visibility only after the view is on its final layer.
        view->show(true);
        traceLayer("expanded", true);
        std::fputs("CarPlay: full width presented at 0,0 1920x1100\n", stderr);
    }

    void restoreContent(bool assist = false) {
        if (sliding) {
            sliding = false;
            slide.stop();
        }
        restoreCards();
        DisplayView *view = content();
        if ((!presented && !narrowFilled) || !view) return;
        touch.cancel();
        const QSize size = restoreSize.isValid() ? restoreSize
                                                 : appWindow()->contentRect().size();
        view->changeParent(reinterpret_cast<DisplayView *>(window.data()));
        view->setFrame(QRect(QPoint(0, 0), size));
        presented = false;
        narrowFilled = false;
        narrowRaised = false;
        setStatusBarHidden(false);
        if (assist) assistReturn ^= ALLPLAY_ASSIST_RETURN;
        traceLayer("restored", true);
        std::fprintf(stderr, "CarPlay: content back in app window %dx%d\n",
                     size.width(), size.height());
    }

    void dismissCamera() {
        if (camera) QObject::disconnect(camera, nullptr, this, nullptr);
        camera = nullptr;
        watchingCamera = cameraVisible = false;
        policy.cameraDismissed(clock.elapsed());
    }

    // QtCar may still be assigning foreground, geometry and popup state
    // inside a signal. Coalesce changes and act on the next event-loop turn.
    void refreshSoon() {
        if (applying) { refreshAfterApply = true; return; }
        if (!refresh.isActive()) refresh.start(0, this);
    }

    // This display connection belongs to the controller. Drain it even for
    // unrelated root properties and our own layout writes, without running
    // the window policy for those notifications.
    void drainNotifications() {
        while (XPending(d)) {
            XEvent ev;
            XNextEvent(d, &ev);
            if (ev.type != PropertyNotify || ev.xproperty.window != DefaultRootWindow(d)) continue;
            if (ev.xproperty.atom == restoreSettings) preferencesChanged = true;
            if (ev.xproperty.atom == request && ev.xproperty.state == PropertyNewValue)
                requestPending = true;
        }
    }

    int qt_metacall(QMetaObject::Call call, int id, void **args) override {
        id = QObject::qt_metacall(call, id, args);
        if (id < 0 || call != QMetaObject::InvokeMetaMethod) return id;
        if (id == 0 && args && args[1] && window && theAppViewManager) {
            auto *popup = reinterpret_cast<QObject *>(*static_cast<PopupView **>(args[1]));
            touch.cancel();
            if (popup && (popup->inherits("CameraPopup") || popup->inherits("CameraPopupV2"))) {
                if (camera != popup) {
                    if (camera) QObject::disconnect(camera, nullptr, this, nullptr);
                    camera = popup;
                    if (!observe(popup, "popupDismissed(PopupView*)", 1))
                        observe(popup, "popupDismissed()", 1);
                }
                cameraVisible = false;
                cameraLastActive = clock.elapsed();
                watchingCamera = true;
                policy.cameraShown(state(), clock.elapsed());
                refreshSoon();
            } else if (popup && !blockers.contains(popup)) {
                blockers.append(popup);
            }
        } else if (id == 1 && sender() == camera.data()) {
            dismissCamera();
            refreshSoon();
        } else if (id == 2) {
            refreshSoon();
        } else if (id == 3 || id == 4) {
            if (!watchingCamera && blockers.isEmpty()) touch.update(content(), id == 3);
        } else if (id == 5) {
            touch.cancel();
        } else if (id == 6) {
            drainNotifications();
            if (requestPending || preferencesChanged) refreshSoon();
        } else if (id == 7) {
            touch.cancel();
            recheckLayers = true;
            refreshSoon();
        } else if (id == 8) {
            if (presented) refreshSoon();
        }
        return id - 9;
    }

    QList<unsigned> takeRequests() {
        QList<unsigned> actions;
        drainNotifications();
        if (!requestPending) return actions;
        requestPending = false;
        Atom type;
        int format;
        unsigned long count, extra;
        unsigned char *data = nullptr;
        // Several toolbar requests can arrive in one timer tick.
        if (XGetWindowProperty(d, DefaultRootWindow(d), request, 0, 8, True, XA_CARDINAL,
                &type, &format, &count, &extra, &data) == Success && data) {
            if (type == XA_CARDINAL && format == 32 && !extra) {
                const auto *values = reinterpret_cast<unsigned long *>(data);
                for (unsigned long i = 0; i < count; ++i) actions.append(unsigned(values[i]));
            } else XDeleteProperty(d, DefaultRootWindow(d), request);
        }
        if (data) XFree(data);
        return actions;
    }

    // CarPlay stays underneath the native strip at its original size.
    // Never write a gear request, change visibility or synthesize a release.
    void checkGearStrip(const WindowState &s) {
        if (!s.presented || !s.active || !s.settled || !s.allowed || s.covered ||
            s.needsCluster() || watchingCamera || !theTouchDevice ||
            (s.gear != Gear::Park && s.gear != Gear::Drive)) {
            gearStrip = {};
            return;
        }
        const QVariant shown = readQtCarValue("GUI_gearSliderShowing");
        if (shown.userType() != qMetaTypeId<bool>()) {
            gearStrip = {};
            return;
        }
        const bool visible = shown.toBool();
        bool temporary = false;
        if (visible && readQtCarValue("GUI_gearStripForceShowRequest").toBool() &&
            !readQtCarValue("GUI_controlsDrawerVizVisible").toBool()) {
            const QVariant required = readQtCarValue("VAPI_gearStripEnable");
            temporary = required.userType() == qMetaTypeId<bool>() && !required.toBool();
        }
        if (!gearStrip.expired(s.gear, visible, temporary,
                               temporary && theTouchDevice->findActiveTouchId() >= 0,
                               clock.elapsed())) return;
        // Use the native timer's own slot. QtCar reevaluates every display
        // condition, including a gateway request arriving during this tick.
        auto *panel = reinterpret_cast<QObject *>(PRNDSidePanel::getPRNDSlidePanel());
        if (panel && panel->inherits("PRNDSidePanel") &&
            QMetaObject::invokeMethod(panel, "resetUserForceOpen", Qt::DirectConnection))
            std::fputs("CarPlay: idle gear strip, released temporary opening\n", stderr);
    }

    void publish(const WindowState &s) {
        // The title bar belongs to QtCar. Never infer content height from the
        // outer AppWindow, or report a requested size before layout completes.
        QSize size = contentSize();
        // While presenting, wait until setFrame has reached the content view.
        if (presented && size.width() <= 1180) return;
        if (narrowFilled && size.height() < 1100) return;
        unsigned flags = policy.flags(s);
        // QtCar needs the actual X11 size transition to bind a fresh layer
        // on re-open. Retain only the phone layout, not the window size.
        if ((publishedSize == QSize(1920, 1100) || (publishedFlags & ALLPLAY_KEEP_WIDE_VIDEO)) &&
            policy.keepFullSurface(s))
            flags = ALLPLAY_CONTROLS | ALLPLAY_KEEP_WIDE_VIDEO;
        if (touch.enabled()) flags |= ALLPLAY_MULTITOUCH;
        flags |= assistReturn;
        if (size.width() < 1180 || size.width() > 1920 ||
            size.height() < 840 || size.height() > 1200 ||
            (size == publishedSize && flags == publishedFlags)) return;
        std::fprintf(stderr, "CarPlay: layout %dx%d flags=%u\n",
                     size.width(), size.height(), flags);
        traceLayer("publish", false);
        std::fprintf(stderr, "[CarPlayLayer] layout=%dx%d previous=%dx%d assist=%d driver_alert=%d active=%d "
                     "allowed=%d settled=%d covered=%d camera=%d\n", size.width(), size.height(),
                     publishedSize.width(), publishedSize.height(), int(s.parkAssist), int(s.driverAlert), int(s.active),
                     int(s.allowed), int(s.settled), int(s.covered), int(watchingCamera));
        unsigned long values[] = {unsigned(size.width()), unsigned(size.height()), flags};
        XChangeProperty(d, DefaultRootWindow(d), layout, XA_CARDINAL, 32, PropModeReplace,
                        reinterpret_cast<unsigned char *>(values), 3);
        XFlush(d);
        publishedSize = size;
        publishedFlags = flags;
    }

    void timerEvent(QTimerEvent *event) override {
        if (event && slide.isActive() && event->timerId() == slide.timerId()) {
            slideTick();
            return;
        }
        refresh.stop();
        if (applying) return;
        if (!window || QCoreApplication::closingDown()) { deleteLater(); return; }
        if (!d && !bind()) return;
        if (!center || !theAppViewManager || !theCenterDisplay) { deleteLater(); return; }
        for (int i = blockers.size()-1; i >= 0; --i) {
            auto *popup = reinterpret_cast<PopupView *>(blockers.at(i).data());
            if (!popup || !popup->isPopupActive()) blockers.removeAt(i);
        }
        if (watchingCamera) {
            auto *popup = reinterpret_cast<PopupView *>(camera.data());
            // isPopupActive() can drop during the exit animation. Prefer
            // popupDismissed, with a grace period for a missed notification
            // or a popup cancelled before first paint.
            if (popup && popup->isPopupActive()) {
                cameraVisible = true;
                cameraLastActive = clock.elapsed();
            } else if (popup && !blockers.isEmpty()) {
                // A stacked popup can temporarily take the camera's place.
                cameraLastActive = clock.elapsed();
            } else if (!popup || clock.elapsed() - cameraLastActive >= (cameraVisible ? 600 : 1000)) {
                dismissCamera();
            }
        }
        auto actions = takeRequests();
        if (preferencesChanged) readPreferences();
        if (actions.isEmpty()) actions.append(0);
        QPointer<QObject> guard(this);
        applying = true;
        for (unsigned requestCode : actions) {
            apply(requestCode);
            if (!guard) return;
            if (!window || !center || !theAppViewManager || !theCenterDisplay) {
                deleteLater();
                return;
            }
        }
        checkLauncher();
        if (!guard) return;
        applying = false;
        // A synchronous Xlib call can buffer a notification and leave the
        // socket empty, so no further activated(int) would wake us for it.
        if (XQLength(d)) drainNotifications();
        if (refreshAfterApply || requestPending || preferencesChanged) refreshSoon();
        refreshAfterApply = false;
    }

    void apply(unsigned requestCode) {
        if (sliding) {
            const WindowState live = state();
            const bool unsafe = live.gear == Gear::Reverse ||
                (live.gear != Gear::Park && live.gear != Gear::Drive) ||
                !live.active || !live.allowed || live.covered || !camera.isNull() ||
                (slideToFull && live.driverAlert);
            if (!requestCode && !unsafe) return;
            finishSlide();
            if (!window || !center || !theAppViewManager || !theCenterDisplay) return;
        }
        WindowState s = state();
        if ((hadForeground && !s.active) || s.gear == Gear::Reverse || s.covered || watchingCamera)
            touch.cancel();
        hadForeground = s.active;
        // A centered content view is only valid while CarPlay is the allowed,
        // uncovered foreground app in P or D. Give the display back to its
        // window before a popup, camera or another app can be drawn below it.
        // Park assist/braking warnings only draw in the left cluster; both the
        // narrow overlay and full-screen CarPlay should stay put while the
        // proximity view toggles during deceleration. Only genuine driver
        // alerts (takeover, hands-on, distraction, drowsiness) give the
        // cluster back immediately.
        if ((presented || narrowFilled) &&
            ((s.gear != Gear::Park && s.gear != Gear::Drive) || !s.active || !s.allowed ||
             s.covered || !camera.isNull() || (presented && s.driverAlert))) {
            restoreContent(s.needsCluster());
            if (appWindow()->contentRect().width() > 1180)
                theCenterDisplay->maximizeAppWindow(name, false);
            s = state();
        }
        // Extend the normal right-hand window to the top edge as well. Leave
        // its native AppWindow alive underneath for QtCar lifecycle and touch.
        if (!presented && !narrowFilled && clock.elapsed() >= narrowRetryAfter && !s.wide &&
            s.active && s.settled && s.allowed && !s.covered && !s.needsCluster() &&
            camera.isNull() && (s.gear == Gear::Park || s.gear == Gear::Drive)) {
            presentNarrowContent();
            if (!window || !center || !theAppViewManager || !theCenterDisplay) return;
            s = state();
        }
        if ((presented || narrowFilled) &&
            (!cluster || recheckLayers || readQtCarValue(blindSpotShowing).toBool())) {
            recheckLayers = false;
            if (!checkOverlayOrder()) s = state();
        }
        const Layout previous = policy.savedLayout();
        const Action action = policy.update(s, requestCode, clock.elapsed());
        if (previous != policy.savedLayout()) saveLayout();
        if (action == Action::Present) {
            QPointer<QObject> guard(this);
            if (narrowFilled && content()) {
                touch.cancel();
                if (beginSlide(QRect(0, 0, 1920, 1100), true)) return;
            }
            presentContent();
            if (!guard || !window || !center || !theAppViewManager || !theCenterDisplay) return;
            s = state();
            if (presented && !s.wide) refreshSoon();
        } else if (action == Action::Shrink || action == Action::Dismiss) {
            if (s.needsCluster() && action == Action::Shrink)
                std::fprintf(stderr, "CarPlay: %s active, right window\n",
                             s.driverAlert ? "driver alert" : "park assist");
            if (presented) {
                const bool animate = action == Action::Shrink && s.active && s.allowed &&
                    !s.covered && camera.isNull() && !s.needsCluster() &&
                    (s.gear == Gear::Park || s.gear == Gear::Drive);
                if (animate && content()) {
                    touch.cancel();
                    restoreCards();
                    presented = false;
                    narrowFilled = true;
                    setStatusBarHidden(true);
                    if (beginSlide(QRect(1920 - 1180, 0, 1180, 1100), false)) return;
                    restoreContent(s.needsCluster());
                    s = state();
                } else {
                    restoreContent(s.needsCluster());
                    s = state();
                }
            }
        }
        if (presented) syncVoiceCards();
        setStatusBarHidden(narrowFilled || presented);
        publish(s);
        checkGearStrip(s);
        switch (action) {
        case Action::Select:
            theAppViewManager->selectApp(name);
            break;
        case Action::Dismiss:
            theAppViewManager->dismissApp(name);
            break;
        case Action::Shrink:
            if (appWindow()->contentRect().width() > 1180)
                theCenterDisplay->maximizeAppWindow(name, false);
            break;
        case Action::Present:
        case Action::Idle: break;
        }
    }
public:
    LayoutController(AppWindow *app, DisplayView *content)
        : QObject(reinterpret_cast<QObject *>(content)),
          window(reinterpret_cast<QObject *>(app)),
          contentObject(reinterpret_cast<QObject *>(content)), contentView(content),
          inputs(installQtCarInputs(contentObject)) {
        clock.start();
        startTimer(100);
    }
    ~LayoutController() override {
        slide.stop();
        if (!QCoreApplication::closingDown()) restoreCards();
        if (!QCoreApplication::closingDown()) setStatusBarHidden(false);
        delete requestNotifier;
        if (d) {
            touch.cancel();
            XDeleteProperty(d, DefaultRootWindow(d), layout);
            XCloseDisplay(d);
        }
    }
};
} // namespace

void installCarPlayLayout(AppWindow *window, DisplayView *content) {
    new LayoutController(window, content);
}
