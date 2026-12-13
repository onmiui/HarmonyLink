# SPDX-License-Identifier: GPL-3.0-only
"""Tkinter front-end: discover phones, receive shares, send files."""
import json
import queue
import threading
import time
import tkinter as tk
from pathlib import Path
from tkinter import filedialog, messagebox, ttk

from . import bootstrap, paths

bootstrap.setup()

from .receiver import Receiver  # noqa: E402
from .sender import SendError, Sender  # noqa: E402


def human(size):
    value = float(size or 0)
    for unit in ('B', 'KiB', 'MiB', 'GiB'):
        if value < 1024 or unit == 'GiB':
            return f'{value:.0f} {unit}' if unit == 'B' else f'{value:.1f} {unit}'
        value /= 1024
    return f'{size} B'


def load_settings():
    default = {'name': '', 'save': str(paths.default_download_dir()), 'auto_accept': False}
    try:
        data = json.loads(paths.settings_path().read_text('utf-8'))
        if isinstance(data, dict):
            default.update({key: data[key] for key in default if key in data})
    except (OSError, ValueError):
        pass
    return default


def save_settings(settings):
    try:
        paths.settings_path().write_text(json.dumps(settings, ensure_ascii=False, indent=2), 'utf-8')
    except OSError:
        pass


class App:
    def __init__(self, root, name=None, interface=None):
        self.root = root
        self.settings = load_settings()
        if name:
            self.settings['name'] = name
        self.interface = interface
        self.events = queue.Queue()
        self.asks = queue.Queue()
        self.sender = None
        self.cancel = threading.Event()
        self.peers = {}
        self.session = None
        self._build()
        self.receiver = None
        self.start_receiver()
        self.root.after(150, self._poll)
        self.root.protocol('WM_DELETE_WINDOW', self.close)

    # -- ui ----------------------------------------------------------------
    def _build(self):
        root = self.root
        root.title('NekoHua · 鸿蒙互联互传')
        root.geometry('820x560')
        root.minsize(720, 480)
        top = ttk.Frame(root, padding=(12, 10))
        top.pack(fill='x')
        ttk.Label(top, text='本机名称').pack(side='left')
        self.name_var = tk.StringVar(value=self.settings['name'])
        entry = ttk.Entry(top, textvariable=self.name_var, width=20)
        entry.pack(side='left', padx=(6, 12))
        entry.bind('<FocusOut>', lambda _event: self.rename())
        ttk.Button(top, text='重新发现', command=self.restart_receiver).pack(side='left')
        self.status_var = tk.StringVar(value='正在启动…')
        ttk.Label(top, textvariable=self.status_var).pack(side='left', padx=12)
        self.auto_var = tk.BooleanVar(value=bool(self.settings.get('auto_accept')))
        ttk.Checkbutton(top, text='自动接收', variable=self.auto_var,
                        command=self.toggle_auto).pack(side='right')

        middle = ttk.Frame(root, padding=(12, 0))
        middle.pack(fill='both', expand=True)
        columns = ('name', 'host', 'kind')
        self.tree = ttk.Treeview(middle, columns=columns, show='headings', height=6)
        for column, title, width in (('name', '设备', 260), ('host', '地址', 200), ('kind', '类型', 120)):
            self.tree.heading(column, text=title)
            self.tree.column(column, width=width, anchor='w')
        self.tree.pack(side='left', fill='both', expand=True)
        self.tree.bind('<Double-1>', lambda _event: self.pick_send())
        side = ttk.Frame(middle, padding=(10, 0))
        side.pack(side='right', fill='y')
        ttk.Button(side, text='发送文件…', command=self.pick_send).pack(fill='x', pady=2)
        ttk.Button(side, text='打开保存目录', command=self.open_folder).pack(fill='x', pady=2)
        ttk.Button(side, text='打开日志', command=self.open_log).pack(fill='x', pady=2)

        bottom = ttk.Frame(root, padding=(12, 8))
        bottom.pack(fill='x')
        self.progress = ttk.Progressbar(bottom, mode='determinate', maximum=1000)
        self.progress.pack(fill='x')
        self.detail_var = tk.StringVar(value='')
        ttk.Label(bottom, textvariable=self.detail_var).pack(anchor='w', pady=(4, 0))

        log_frame = ttk.Frame(root, padding=(12, 0, 12, 10))
        log_frame.pack(fill='both', expand=True)
        self.log_text = tk.Text(log_frame, height=8, wrap='none', state='disabled')
        scroll = ttk.Scrollbar(log_frame, command=self.log_text.yview)
        self.log_text.configure(yscrollcommand=scroll.set)
        self.log_text.pack(side='left', fill='both', expand=True)
        scroll.pack(side='right', fill='y')

    def log(self, message):
        self.events.put(('log', f'[{time.strftime("%H:%M:%S")}] {message}'))

    # -- receiver ----------------------------------------------------------
    def start_receiver(self):
        destination = Path(self.settings['save']).expanduser()
        destination.mkdir(parents=True, exist_ok=True)
        self.receiver = Receiver(self.current_name(), destination, interface_ip=self.interface,
                                 approve=self._approve, on_peer=lambda peer: self.events.put(('peer', peer)),
                                 on_session=lambda session: self.events.put(('session', session)),
                                 on_progress=lambda session: self.events.put(('progress', session)),
                                 on_log=self.log)
        self.receiver.start()

    def restart_receiver(self):
        self.rename()
        if self.receiver is not None:
            self.receiver.stop()
        self.peers.clear()
        self.tree.delete(*self.tree.get_children())
        self.status_var.set('正在重新发现…')
        self.start_receiver()

    def current_name(self):
        return (self.name_var.get().strip() or 'NekoHua')[:60]

    def rename(self):
        name = self.current_name()
        if name != self.settings.get('name'):
            self.settings['name'] = name
            save_settings(self.settings)
            self.restart_receiver()

    def toggle_auto(self):
        self.settings['auto_accept'] = bool(self.auto_var.get())
        save_settings(self.settings)

    def _approve(self, count, total):
        if self.settings.get('auto_accept'):
            self.log(f'自动接收 {count} 个文件（{human(total)}）')
            return True
        answer = {'ok': False}
        done = threading.Event()
        self.asks.put((count, total, answer, done))
        done.wait(25)
        return answer['ok']

    # -- sending -----------------------------------------------------------
    def selected_peer(self):
        selection = self.tree.selection()
        if not selection:
            return None
        return self.peers.get(selection[0])

    def pick_send(self):
        peer = self.selected_peer()
        if peer is None:
            messagebox.showinfo('NekoHua', '请先在列表中选择一台设备')
            return
        files = filedialog.askopenfilenames(title='选择要发送的文件')
        if not files:
            return
        self.log(f"发送到 {peer['name']}：{len(files)} 个文件")
        self.progress.configure(mode='determinate', maximum=1000, value=0)
        self.cancel.clear()

        def work():
            sender = Sender(self.current_name())
            self.sender = sender
            try:
                result = sender.send(peer, list(files), on_progress=self._progress, cancel=self.cancel)
                self.events.put(('sent', result))
            except SendError as error:
                self.events.put(('send-failed', str(error)))
            except Exception as error:  # noqa: BLE001
                self.events.put(('send-failed', f'{type(error).__name__}: {error}'))
            finally:
                self.sender = None

        threading.Thread(target=work, name='nekohua-sender', daemon=True).start()

    def _progress(self, done, total):
        self.events.put(('send-progress', (done, total)))

    def open_folder(self):
        folder = Path(self.settings['save']).expanduser()
        folder.mkdir(parents=True, exist_ok=True)
        import os
        os.startfile(str(folder))  # noqa: S606 - open Explorer

    def open_log(self):
        import os
        paths.log_path().touch(exist_ok=True)
        os.startfile(str(paths.log_path()))  # noqa: S606

    # -- polling -----------------------------------------------------------
    def _poll(self):
        try:
            self._drain_events()
            self._drain_asks()
        finally:
            self.root.after(200, self._poll)

    def _drain_events(self):
        dirty = False
        while True:
            try:
                kind, payload = self.events.get_nowait()
            except queue.Empty:
                break
            if kind == 'log':
                self._append_log(payload)
            elif kind == 'peer':
                self.peers[payload['id']] = payload
                dirty = True
            elif kind == 'session':
                self.session = payload
                self._show_session(payload)
            elif kind == 'progress':
                self._show_session(payload)
            elif kind == 'send-progress':
                done, total = payload
                self.progress.configure(value=int(1000 * done / max(total, 1)))
                self.detail_var.set(f'发送中 {human(done)}/{human(total)}')
            elif kind == 'sent':
                self.progress.configure(value=1000)
                self.detail_var.set(f'发送完成：{human(payload["total"])}，用时 {payload["elapsed"]}s')
            elif kind == 'send-failed':
                self.progress.configure(value=0)
                self.detail_var.set('发送失败')
                self._append_log(f'发送失败：{payload}')
        if dirty or not self.tree.get_children():
            self._render_peers()

    def _render_peers(self):
        existing = set(self.tree.get_children())
        wanted = {}
        for peer in sorted(self.peers.values(), key=lambda item: item['name'].lower()):
            wanted[peer['id']] = (peer['name'], f"{peer['host']}:{peer['port']}", peer['kind'])
        for key in existing - set(wanted):
            self.tree.delete(key)
        for key, values in wanted.items():
            if key in existing:
                if tuple(self.tree.item(key, 'values')) != values:
                    self.tree.item(key, values=values)
            else:
                self.tree.insert('', 'end', iid=key, values=values)
        if self.receiver is not None and self.receiver.local is not None:
            self.status_var.set(
                f"本机 {self.receiver.local.address}:{self.receiver.port} · 可见设备 {len(self.peers)} 台")
        elif self.receiver is not None and self.receiver.error:
            self.status_var.set(f'发现服务异常：{self.receiver.error}')

    def _show_session(self, session):
        snapshot = session.snapshot()
        state = snapshot['state']
        label = {'handshake': '握手中', 'waiting-approval': '等待确认', 'receiving': '接收中',
                 'completed': '接收完成', 'declined': '已拒绝', 'cancelled': '已取消',
                 'failed': '失败', 'connecting': '连接中'}.get(state, state)
        total = snapshot['total'] or 0
        done = snapshot['bytes']
        self.progress.configure(value=int(1000 * done / max(total, 1)))
        text = f"{label} · {snapshot['peer']} · {human(done)}/{human(total)}"
        if snapshot['detail']:
            text += f" · {snapshot['detail']}"
        self.detail_var.set(text)
        if state == 'completed':
            self._append_log(f"接收完成：{len(snapshot['files'])} 个文件 → {self.settings['save']}")
            self._render_peers()

    def _drain_asks(self):
        while True:
            try:
                count, total, answer, done = self.asks.get_nowait()
            except queue.Empty:
                return
            text = f'接收 {count} 个文件（{human(total)}）？\n保存到：{self.settings["save"]}'
            answer['ok'] = messagebox.askyesno('NekoHua · 接收文件', text)
            done.set()

    def _append_log(self, line):
        self.log_text.configure(state='normal')
        self.log_text.insert('end', line + '\n')
        self.log_text.see('end')
        self.log_text.configure(state='disabled')

    # -- shutdown ----------------------------------------------------------
    def close(self):
        try:
            self.settings['name'] = self.current_name()
            save_settings(self.settings)
        finally:
            if self.receiver is not None:
                self.receiver.stop()
            if self.sender is not None:
                self.cancel.set()
            self.root.destroy()


def run(args):
    root = tk.Tk()
    try:
        root.call('tk', 'scaling', 1.25)
    except tk.TclError:
        pass
    App(root, name=getattr(args, 'name', None), interface=getattr(args, 'interface', None))
    root.mainloop()
    return 0
