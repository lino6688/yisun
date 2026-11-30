import ctypes, time
ctypes.windll.user32.SetProcessDPIAware()
import numpy as np
from PIL import ImageGrab

OUT = r"tools/v251/after-click.png"

def blue_button(shot):
    a = np.array(shot)[:, :, :3].astype(int)
    r, g, b = a[:, :, 0], a[:, :, 1], a[:, :, 2]
    # 品牌蓝 #4C8DFF 实心按钮
    mask = (b > 225) & (r > 55) & (r < 115) & (g > 115) & (g < 180)
    mask[:900, :] = False       # 只看下半屏（关于页的「检查更新」在下方）
    mask[:, :2300] = False      # 只看右侧（避开左侧品牌图标）
    ys, xs = np.nonzero(mask)
    if len(xs) < 400:
        return None
    return int(xs.mean()), int(ys.mean()), len(xs)

shot = ImageGrab.grab()
pt = blue_button(shot)
print("button:", pt)
if pt is None:
    raise SystemExit("没找到「检查更新」按钮")

x, y, _ = pt
ctypes.windll.user32.SetCursorPos(x, y); time.sleep(0.3)
ctypes.windll.user32.mouse_event(0x0002, 0, 0, 0, 0); time.sleep(0.08)
ctypes.windll.user32.mouse_event(0x0004, 0, 0, 0, 0)
time.sleep(4.0)     # 等真实网络请求回来
shot2 = ImageGrab.grab()
shot2.crop((1400, 1020, 2800, 1340)).save(OUT)
print("saved", OUT)
