import ctypes
import os
import time
from PIL import Image
from pywinauto import Desktop
from config import ACTION_TIMEOUT, ARTIFACT_DIR


class BasePage:
    def __init__(self, window):
        self.window = window

    def by_id(self, auto_id, **kw):
        """AutomationId — most stable locator for WPF."""
        return self.window.child_window(auto_id=auto_id, **kw)

    def by_name(self, name, **kw):
        return self.window.child_window(title=name, **kw)

    def wait_visible(self, spec, timeout=ACTION_TIMEOUT):
        spec.wait("visible", timeout=timeout)
        return spec

    def wait_enabled(self, spec, timeout=ACTION_TIMEOUT):
        spec.wait("enabled", timeout=timeout)
        return spec

    def wait_window(self, title, timeout=ACTION_TIMEOUT):
        dlg = self.window.child_window(title=title, control_type="Window")
        try:
            dlg.wait("visible", timeout=timeout)
            return dlg
        except Exception:
            top_dlg = Desktop(backend="uia").window(title=title, control_type="Window")
            top_dlg.wait("visible", timeout=timeout)
            return top_dlg

    def wait_until(self, fn, timeout=ACTION_TIMEOUT, interval=0.25):
        deadline = time.time() + timeout
        last_err = None
        while time.time() < deadline:
            try:
                if fn():
                    return True
            except Exception as exc:
                last_err = exc
            time.sleep(interval)
        raise TimeoutError(f"Condition not met within {timeout}s (last={last_err})")

    def click(self, spec):
        self.wait_visible(spec)
        ctrl = spec.wrapper_object()
        ctype = getattr(ctrl.element_info, "control_type", "")
        if ctype == "RadioButton":
            ctrl.select()
            return
        if ctype == "CheckBox":
            ctrl.toggle()
            return
        for method_name in ("invoke", "select", "toggle"):
            fn = getattr(ctrl, method_name, None)
            if callable(fn):
                try:
                    fn()
                    return
                except Exception:
                    pass
        spec.click_input()

    def type_text(self, spec, text):
        self.wait_visible(spec)
        ctrl = spec.wrapper_object()
        try:
            ctrl.set_edit_text(text)
        except Exception:
            import pywinauto.keyboard as kb
            ctrl.click_input()
            kb.send_keys("^a")
            kb.send_keys(text, with_spaces=True)

    def get_text(self, spec):
        self.wait_visible(spec)
        ctrl = spec.wrapper_object()
        for attr in ("window_text", "get_value"):
            try:
                v = getattr(ctrl, attr)()
                if v:
                    return v
            except Exception:
                pass
        return ""

    def screenshot(self, name):
        os.makedirs(ARTIFACT_DIR, exist_ok=True)
        path = os.path.join(ARTIFACT_DIR, f"{name}.png")
        try:
            self.window.capture_as_image().save(path)
            return path
        except Exception:
            return self._capture_via_print_window(path)

    def _capture_via_print_window(self, path):
        import win32gui
        import win32ui

        hwnd = self.window.handle
        left, top, right, bottom = win32gui.GetWindowRect(hwnd)
        w, h = max(1, right - left), max(1, bottom - top)
        hwnd_dc = win32gui.GetWindowDC(hwnd)
        mfc_dc = win32ui.CreateDCFromHandle(hwnd_dc)
        save_dc = mfc_dc.CreateCompatibleDC()
        bmp = win32ui.CreateBitmap()
        bmp.CreateCompatibleBitmap(mfc_dc, w, h)
        save_dc.SelectObject(bmp)
        # PW_RENDERFULLCONTENT = 2 for WPF hardware-accelerated surfaces
        ctypes.windll.user32.PrintWindow(hwnd, save_dc.GetSafeHdc(), 2)
        bmp_info = bmp.GetInfo()
        bmp_str = bmp.GetBitmapBits(True)
        img = Image.frombuffer("RGB", (bmp_info["bmWidth"], bmp_info["bmHeight"]), bmp_str, "raw", "BGRX", 0, 1)
        img.save(path)
        win32gui.DeleteObject(bmp.GetHandle())
        save_dc.DeleteDC()
        mfc_dc.DeleteDC()
        win32gui.ReleaseDC(hwnd, hwnd_dc)
        return path
