import json, os, queue, sys, threading, time, tkinter as tk
from tkinter import messagebox, ttk

class Rpc:
    def __init__(self):
        self.next_id=1; self.pending={}; self.notifications=queue.Queue(); self.closed=False
        threading.Thread(target=self._reader,daemon=True).start()
    def _reader(self):
        for line in sys.stdin:
            try: obj=json.loads(line)
            except Exception as e: print(f"invalid host json: {e}",file=sys.stderr); continue
            if "id" in obj and ("result" in obj or "error" in obj):
                q=self.pending.pop(obj["id"],None)
                if q: q.put(obj)
            else: self.notifications.put(obj)
        self.closed=True
    def request(self,method,params=None,timeout=20):
        rid=self.next_id; self.next_id+=1; q=queue.Queue(); self.pending[rid]=q
        print(json.dumps({"jsonrpc":"2.0","id":rid,"method":method,"params":params or {}},ensure_ascii=False),flush=True)
        obj=q.get(timeout=timeout)
        if "error" in obj: raise RuntimeError(obj["error"].get("message","RPC error"))
        return obj.get("result")
    def notify(self,method,params=None):
        print(json.dumps({"jsonrpc":"2.0","method":method,"params":params or {}},ensure_ascii=False),flush=True)

rpc=Rpc()
DATA=os.path.join(os.environ.get("LOCALAPPDATA",os.path.expanduser("~")),"WinSpliter","ToolData","unified-input")
SETTINGS=os.path.join(DATA,"settings.json")
os.makedirs(DATA,exist_ok=True)

def load_settings():
    try:
        with open(SETTINGS,"r",encoding="utf-8") as f:return json.load(f)
    except Exception:return {"targets":{}}
def save_settings(data):
    with open(SETTINGS,"w",encoding="utf-8") as f:json.dump(data,f,ensure_ascii=False,indent=2)

class App:
    def __init__(self,root):
        self.root=root; self.root.title("WinSpliter - 統一入力"); self.root.geometry("760x650")
        self.settings=load_settings(); self.ctx=None; self.rows={}
        self.text=tk.Text(root,height=9,wrap="word"); self.text.pack(fill="x",padx=10,pady=(10,5))
        top=ttk.Frame(root); top.pack(fill="x",padx=10)
        ttk.Button(top,text="Pane更新",command=self.refresh).pack(side="left")
        ttk.Button(top,text="選択先へ貼り付け",command=lambda:self.run(False)).pack(side="left",padx=6)
        ttk.Button(top,text="貼り付けて送信",command=lambda:self.run(True)).pack(side="left")
        ttk.Button(top,text="閉じる",command=self.close).pack(side="right")
        self.canvas=tk.Canvas(root); self.scroll=ttk.Scrollbar(root,orient="vertical",command=self.canvas.yview); self.list=ttk.Frame(self.canvas)
        self.list.bind("<Configure>",lambda e:self.canvas.configure(scrollregion=self.canvas.bbox("all")))
        self.canvas.create_window((0,0),window=self.list,anchor="nw"); self.canvas.configure(yscrollcommand=self.scroll.set)
        self.canvas.pack(side="left",fill="both",expand=True,padx=(10,0),pady=8); self.scroll.pack(side="right",fill="y",padx=(0,10),pady=8)
        self.result=tk.Text(root,height=8,state="disabled"); self.result.pack(fill="x",padx=10,pady=(0,10))
        self.root.protocol("WM_DELETE_WINDOW",self.close); self.refresh()
    def log(self,s):
        self.result.configure(state="normal"); self.result.insert("end",s+"\n"); self.result.see("end"); self.result.configure(state="disabled")
    def refresh(self):
        def work():
            try:self.ctx=rpc.request("workspace.getContext")
            except Exception as e:self.root.after(0,lambda:self.log(f"Pane取得失敗: {e}"));return
            self.root.after(0,self.build_rows)
        threading.Thread(target=work,daemon=True).start()
    def build_rows(self):
        for w in self.list.winfo_children():w.destroy()
        self.rows={}; targets=self.settings.setdefault("targets",{})
        for pane in self.ctx.get("panes",[]):
            pid=pane["paneId"]; row=ttk.Frame(self.list); row.pack(fill="x",pady=3)
            enabled=tk.BooleanVar(value=targets.get(pid,{}).get("enabled",False)); mode=tk.StringVar(value=targets.get(pid,{}).get("sendMode","none")); status=tk.StringVar(value="登録済" if "relativeX" in targets.get(pid,{}) else "未登録")
            ttk.Checkbutton(row,variable=enabled).pack(side="left"); ttk.Label(row,text=f'{pane["index"]+1}: {pane.get("windowTitle") or pane.get("title")}',width=42).pack(side="left")
            ttk.Combobox(row,textvariable=mode,values=("none","enter","ctrl-enter"),width=11,state="readonly").pack(side="left",padx=4)
            ttk.Label(row,textvariable=status,width=8).pack(side="left")
            ttk.Button(row,text="登録",command=lambda p=pane:self.register(p)).pack(side="left",padx=3)
            ttk.Button(row,text="解除",command=lambda p=pid:self.clear(p)).pack(side="left")
            self.rows[pid]=(pane,enabled,mode,status)
            enabled.trace_add("write",lambda *_args,p=pid,v=enabled:self.update_enabled(p,v.get()))
            mode.trace_add("write",lambda *_args,p=pid,v=mode:self.update_mode(p,v.get()))
    def update_enabled(self,pid,val):self.settings.setdefault("targets",{}).setdefault(pid,{})["enabled"]=bool(val);save_settings(self.settings)
    def update_mode(self,pid,val):self.settings.setdefault("targets",{}).setdefault(pid,{})["sendMode"]=val;save_settings(self.settings)
    def register(self,pane):
        self.log(f'{pane["index"]+1}番Paneの入力欄を15秒以内にクリックしてください。')
        def work():
            try:r=rpc.request("pointer.capture",{"workspaceId":self.ctx["workspaceId"],"paneId":pane["paneId"],"button":"left","timeoutMs":15000,"prompt":"入力欄をクリックしてください"},20)
            except Exception as e:self.root.after(0,lambda:self.log(f"登録失敗: {e}"));return
            def apply():
                if not r.get("captured"):self.log("登録をキャンセルしました。");return
                t=self.settings.setdefault("targets",{}).setdefault(pane["paneId"],{})
                t.update({"workspaceId":self.ctx["workspaceId"],"paneIndex":pane["index"],"relativeX":r["relativePoint"]["x"],"relativeY":r["relativePoint"]["y"],"processName":r.get("processName",pane.get("processName","")),"windowClass":r.get("windowClass",pane.get("windowClass","")),"windowTitleHint":r.get("windowTitle",pane.get("windowTitle","")),"sendMode":t.get("sendMode","none"),"enabled":True})
                save_settings(self.settings); self.log("登録しました。"); self.refresh()
            self.root.after(0,apply)
        threading.Thread(target=work,daemon=True).start()
    def clear(self,pid):self.settings.setdefault("targets",{}).pop(pid,None);save_settings(self.settings);self.refresh()
    def selected(self):return [(p,e.get(),m.get(),self.settings.get("targets",{}).get(pid)) for pid,(p,e,m,_s) in self.rows.items() if e.get() and self.settings.get("targets",{}).get(pid)]
    def run(self,send):
        text=self.text.get("1.0","end-1c")
        if not text:return messagebox.showinfo("統一入力","文章を入力してください。")
        items=self.selected()
        if not items:return messagebox.showinfo("統一入力","登録済みの送信先を選択してください。")
        if send and not messagebox.askokcancel("送信確認",f"{len(items)}個のPaneへ貼り付け、設定されたキーを送信しますか？"):return
        def work():
            for pane,_enabled,mode,target in items:
                try:
                    rpc.request("pane.validate",{"paneId":pane["paneId"]})
                    base={"workspaceId":self.ctx["workspaceId"],"paneId":pane["paneId"],"relativePoint":{"x":target["relativeX"],"y":target["relativeY"]},"processName":target.get("processName",""),"windowClass":target.get("windowClass","")}
                    rpc.request("input.click",base);time.sleep(.12)
                    rpc.request("input.paste",{"workspaceId":self.ctx["workspaceId"],"paneId":pane["paneId"],"text":text,"preserveClipboard":True});time.sleep(.08)
                    if send and mode!="none":
                        mods=["Ctrl"] if mode=="ctrl-enter" else []
                        rpc.request("input.key",{"workspaceId":self.ctx["workspaceId"],"paneId":pane["paneId"],"key":"Enter","modifiers":mods})
                    self.root.after(0,lambda n=pane.get("windowTitle") or pane["title"]:self.log(f"成功: {n}"))
                except Exception as e:self.root.after(0,lambda n=pane.get("windowTitle") or pane["title"],x=e:self.log(f"失敗: {n}: {x}"))
        threading.Thread(target=work,daemon=True).start()
    def close(self):
        try:rpc.notify("host.closeTool")
        except Exception:pass
        self.root.destroy()

root=tk.Tk();App(root);root.mainloop()
