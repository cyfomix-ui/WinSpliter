import json,queue,sys,threading,tkinter as tk
from tkinter import ttk
pending={}; counter=1
def reader():
    for line in sys.stdin:
        try:o=json.loads(line)
        except Exception as e:print(e,file=sys.stderr);continue
        if "id" in o and o["id"] in pending:pending.pop(o["id"]).put(o)
threading.Thread(target=reader,daemon=True).start()
def request(method):
    global counter
    i=counter;counter+=1;q=queue.Queue();pending[i]=q
    print(json.dumps({"jsonrpc":"2.0","id":i,"method":method,"params":{}}),flush=True)
    o=q.get(timeout=10)
    if "error" in o:raise RuntimeError(o["error"]["message"])
    return o["result"]
root=tk.Tk();root.title("WinSpliter - Workspace Info");root.geometry("900x420")
tree=ttk.Treeview(root,columns=("index","process","title","hwnd","bounds"),show="headings")
for c,t,w in [("index","Pane",55),("process","Process",100),("title","Title",330),("hwnd","HWND",130),("bounds","Bounds",220)]:tree.heading(c,text=t);tree.column(c,width=w)
tree.pack(fill="both",expand=True,padx=8,pady=8)
def refresh():
    for x in tree.get_children():tree.delete(x)
    def work():
        try:ctx=request("workspace.getContext")
        except Exception as e:root.after(0,lambda:root.title(str(e)));return
        def apply():
            for p in ctx.get("panes",[]):
                b=p["contentBoundsScreen"];tree.insert("", "end",values=(p["index"]+1,p["processName"],p["windowTitle"],p["managedHwnd"],f'{b["x"]},{b["y"]} {b["width"]}x{b["height"]}'))
        root.after(0,apply)
    threading.Thread(target=work,daemon=True).start()
ttk.Button(root,text="更新",command=refresh).pack(pady=(0,8));refresh();root.mainloop()
