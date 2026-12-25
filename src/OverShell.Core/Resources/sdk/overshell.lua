---@meta
-- OverShell Lua SDK v1 · API level 2. Editor declarations only; keep in sdk/, outside modes/.
-- Lists are copies. Read them in callbacks and queue actions using live IDs.

---@alias OverShellStrategy 'start'|'beforeCurrent'|'afterCurrent'|'groupStart'|'groupEnd'|'projectEnd'|'end'
---@alias OverShellPosition OverShellStrategy|{before:string}|{after:string}
---@alias OverShellDirection 'left'|'right'|'above'|'below'
---@alias OverShellView 'terminal'|'herd'|'dashboard'|'zen'
---@alias OverShellAgentState 'Unknown'|'Idle'|'Working'|'Blocked'|'Done'|'Error'|'Exited'
---@alias OverShellSetting
---| 'tabs.newTabPosition' | 'tabs.labelMode' | 'tabs.twoLine' | 'tabs.showHarnessGlyph'
---| 'tabs.showDuplicateIds' | 'tabs.showPickerNumbers' | 'tabs.aliasDisplay'
---| 'theme' | 'style' | 'density' | 'view' | 'window.terminalOpacity' | 'window.backdrop'
---| 'keys.leader' | 'keys.altFree' | 'keys.vimNavigation' | 'keys.hints'
---| 'attention.order' | 'attention.presentation' | 'dashboard.previewMode' | 'dashboard.hoverPreview'

---@class OverShellTab
---@field id string Live page ID. A split has one page and several block IDs.
---@field index integer One-based visual position, for display only.
---@field title string
---@field label string
---@field active boolean
---@field group? string
---@field window string
---@field block string Selected pane on this page.
---@field panes string[] All pane IDs including stack members.
---@field app string
---@field host string
---@field cwd string
---@field profile? string
---@field profileId? string
---@field project? string
---@field scratch boolean
---@field isAgent boolean
---@field harness? string
---@field state? OverShellAgentState

---@class OverShellPane
---@field id string Live block ID, also the terminal ID for a terminal pane.
---@field tab string Containing page ID.
---@field window string
---@field app string
---@field title string
---@field host string
---@field cwd string
---@field mode? string
---@field key? string
---@field visible boolean
---@field focused boolean
---@field presentation 'tab'|'floating'|'detached'|'pinned'|'hidden'|'split'
---@field profile? string
---@field scratch boolean
---@field isAgent boolean
---@field harness? string
---@field state? OverShellAgentState
---@field needsAttention boolean

---@class OverShellAgent: OverShellPane
---@field session? string
---@field summary? string

---@class OverShellWindow
---@field id string 'main' or a live detached window ID.
---@field main boolean
---@field title string
---@field workspace string

---@class OverShellWorkspace
---@field id string Live workspace generation, used by workspaces.focus.
---@field name string
---@field pool string
---@field current boolean
---@field attached boolean
---@field tabs integer
---@field isolated? boolean

---@class OverShellRecipe
---@field id string Recipe slug, used by workspaces.open or projects.open.
---@field name string
---@field description? string

---@class OverShellProject
---@field id string
---@field name string
---@field root string Git worktree root or working folder.

---@class OverShellCommand
---@field id string Registered ID, including lua. or mode. when applicable.
---@field title string
---@field category string
---@field keys? string

---@class OverShellPlacementContext
---@field id? string Originating block ID, when it has a visible tab.
---@field tab? string Originating page ID.
---@field current? OverShellTab Originating tab, if in the strip.
---@field tabs OverShellTab[] Strip order before insertion.
---@field workspace string
---@field instance OverShellWorkspace
---@field view OverShellView
---@field controlled boolean
---@field settings table<OverShellSetting, string|number|boolean>
---@field new {cwd:string, app:string, profile?:string, reason:string, label?:string, group?:string, scratch:boolean, oneShot:boolean, activate:boolean, floating:boolean}

---@class OverShellOwner
---@field id string
---@field app string
---@field title string
---@field cwd string
---@field session? string
---@field url? string Last detected loopback server
---@field summary? string

---@class OverShellContext: OverShellOwner
---@field workspace string
---@field instance OverShellWorkspace
---@field window? string
---@field view OverShellView
---@field host string
---@field tab string Originating layout page ID. Use ctx.id for its pane.
---@field tabs OverShellTab[]
---@field current? OverShellTab Selected tab when the snapshot was taken.
---@field settings table<OverShellSetting, string|number|boolean>
---@field controlled boolean
---@field focused boolean
---@field mode? string
---@field blocks OverShellPane[]
---@field source? string Direct companion owner ID
---@field owner? OverShellOwner
---@field key? string Companion key
---@field event? string
---@field companions table<string, string> Current session: companion key to block ID
---@field input table<string, any>
---@field data table<string, any>

---@class OverShellTabEvent: OverShellContext
---@field data {tab:OverShellTab, reason:string, from?:integer} The affected page at the time of the event, including after close.

---@class OverShellField
---@field type? 'string'|'url'|'path'|'integer'|'number'|'boolean'|'array'|'object'
---@field required? boolean
---@field default? any
---@field description? string
---@field label? string
---@field multiline? boolean

---@class OverShellMode
---@field version? 1
---@field id string
---@field name? string
---@field description? string
---@field keys? string
---@field allowControl? boolean
---@field inputs? table<string, OverShellField>
---@field run fun(ctx:OverShellContext)

---@class OverShellPlacement
---@field mode? 'tab'|'split'|'floating'|'detached'
---@field direction? 'left'|'above'|'right'|'below'
---@field size? string
---@field width? string
---@field height? string

---@class OverShellOpen
---@field app? string
---@field intent? string
---@field title? string
---@field source? string
---@field cwd? string
---@field activate? boolean
---@field new? boolean
---@field input? table<string, any>
---@field content? table<string, any>
---@field presentation? OverShellPlacement
---@field position? OverShellPosition Applies to a fresh tab, not a split or a reused instance.
---@field companion? {of?:string, key?:string, follow?:boolean}

---@class OverShellCompanion: OverShellOpen
---@field of? string
---@field key? string
---@field follow? boolean

---@class OverShellPicker: OverShellOpen
---@field key? string
---@field timeoutSeconds? integer

---@class OverShellSmartOpen: OverShellOpen
---@field target string

---@class OverShellApp
---@field id string
---@field name? string
---@field host? string
---@field executable? string
---@field arguments? string[]
---@field process? {executable:string,arguments?:string[]}
---@field dataSource? {executable:string,arguments?:string[]}
---@field profile? string
---@field cwd? string
---@field browserProfile? string
---@field icon? string
---@field accent? string
---@field adapter? 'yazi'
---@field onExit? 'keep'|'closeOnSuccess'|'closeAlways'
---@field instance? {scope?:string,keepAlive?:boolean,reuse?:boolean,restore?:boolean}
---@field scope? 'new'|'global'|'window'|'tab'|'block'|'directory'|'worktree'
---@field presentation? OverShellPlacement|string
---@field provides? string[]
---@field events? string[]
---@field capabilities? string[]
---@field connections? {from:string,event:string,to:string,action:string,arguments?:table}[]
---@field content? table<string, any>
---@field input? table<string, any>
---@field layout? table<string, any>
---@field allowControl? boolean

---@class OverShellDuplicate
---@field label? string
---@field group? string
---@field activate? boolean
---@field position? OverShellPosition Defaults to after the source page.

---@class OverShellNewTab: OverShellDuplicate
---@field profile? string
---@field cwd? string Defaults to the caller's working directory.
---@field alias? string
---@field scratch? boolean
---@field onExit? 'keep'|'closeOnSuccess'|'closeAlways'
---@field restore? boolean
---@field history? boolean
---@field command? string Type once when the prompt is ready.
---@field prompt? string
---@field process? {executable:string,arguments?:string[]} One-shot executable, mutually exclusive with command.

---@class OverShellNewAgent: OverShellDuplicate
---@field harness string Agent rule with a configured launch command.
---@field prompt? string
---@field profile? string
---@field cwd? string
---@field alias? string
---@field scratch? boolean

---@class OverShellSplit: OverShellOpen
---@field direction? OverShellDirection
---@field size? string New pane share, e.g. '40%'.

---@class OverShellTabs
---@field list fun():OverShellTab[]
---@field current fun():OverShellTab?
---@field get fun(id:string):OverShellTab? Accepts a page or pane ID.
---@field open fun(options?:OverShellNewTab)
---@field duplicate fun(id:string, options?:OverShellDuplicate) Start another shell; does not clone a conversation.
---@field move fun(options:{id:string,position:OverShellPosition}) Moves the complete live page.
---@field focus fun(id:string)
---@field rename fun(id:string,name?:string) Omit the name to restore automatic naming.
---@field group fun(id:string,name?:string) Omit the group to ungroup.
---@field placement fun(policy:fun(ctx:OverShellPlacementContext):OverShellPosition?) One read-only policy; nil uses the setting.
---@field on fun(event:'opened'|'focused'|'activated'|'moved'|'grouped'|'renamed'|'closed',callback:fun(e:OverShellTabEvent))

---@class OverShellPanes
---@field list fun(tab?:string):OverShellPane[]
---@field get fun(id:string):OverShellPane?
---@field current fun():OverShellPane? Originating pane.
---@field split fun(options?:OverShellSplit)
---@field resize fun(id:string,size:string)
---@field move fun(options:{id:string,to:string,direction?:OverShellDirection,size?:string})
---@field stack fun(id:string,to:string)
---@field swap fun(id:string,direction:OverShellDirection)
---@field focus fun(id?:string)
---@field balance fun(id?:string)
---@field maximize fun(id?:string)
---@field hide fun(id?:string)
---@field show fun(id?:string)
---@field float fun(id?:string)
---@field detach fun(id?:string)
---@field promote fun(id?:string)
---@field on fun(event:string,callback:fun(e:OverShellContext))

---@class OverShellWindows
---@field list fun():OverShellWindow[]
---@field get fun(id:string):OverShellWindow?
---@field current fun():OverShellWindow?
---@field focus fun(id:string)
---@field open fun() A new terminal window in this workspace.
---@field detach fun(pane?:string)

---@class OverShellWorkspaces
---@field current fun():OverShellWorkspace
---@field list fun():OverShellWorkspace[] Live instances in this pool.
---@field recipes fun():OverShellRecipe[]
---@field open fun(name:string) Open a personal recipe here.
---@field focus fun(id:string) Focus or reattach by generation ID.

---@class OverShellAgents
---@field list fun():OverShellAgent[]
---@field current fun():OverShellAgent?
---@field get fun(id:string):OverShellAgent?
---@field focus fun(id:string)
---@field open fun(options:OverShellNewAgent)
---@field on fun(event:'stateChanged'|'completed',callback:fun(e:OverShellContext))

---@class OverShellProjects
---@field list fun():OverShellProject[]
---@field current fun():OverShellProject?
---@field tasks fun():string[] Approved project tasks.
---@field workspaces fun():OverShellRecipe[] Approved project recipes.
---@field task fun(id:string)
---@field open fun(id:string)

---@class OverShellCommands
---@field register fun(command:OverShellMode)
---@field list fun():OverShellCommand[]
---@field get fun(id:string):OverShellCommand?
---@field run fun(id:string,args?:table<string,any>) Use the complete registered ID.

---@class OverShellSettings
---@field list fun():table<OverShellSetting,string|number|boolean>
---@field get fun(path:OverShellSetting):string|number|boolean|nil
---@field set fun(path:OverShellSetting,value:string|number|boolean) Validated, persisted JSONC edit.
---@field on fun(event:'changed',callback:fun(e:OverShellContext))

---@class OverShellUi
---@overload fun(request:OverShellOpen)
---@field open fun(request:OverShellOpen)
---@field panel fun(request:OverShellOpen)
---@field notify fun(message:string)
---@field pick fun(request:OverShellPicker)
---@field feedback fun(request:{text?:string,history?:boolean})
---@field view fun(id:OverShellView)

---@class OverShellSDK
---@field version 1
---@field apiLevel 2
---@field plugin? {id:string, version:string, options:fun():table<string,string|number|boolean>} Approved packages only. Read options inside a callback.
---@field tabs OverShellTabs
---@field panes OverShellPanes
---@field windows OverShellWindows
---@field workspaces OverShellWorkspaces
---@field agents OverShellAgents
---@field projects OverShellProjects
---@field commands OverShellCommands
---@field settings OverShellSettings
---@field events {on:fun(event:string,callback:fun(e:OverShellContext))}
---@field mode {register:fun(mode:OverShellMode),open:fun(mode:{id:string,input?:table}),hide:fun(id:string),show:fun(id:string),toggle:fun(id:string)}
---@field command fun(command:OverShellMode)
---@field app {register:fun(app:OverShellApp),open:fun(id:string),toggle:fun(id:string)}
---@field intent {register:fun(intent:{id:string,name?:string,inputs?:table<string,OverShellField>,default?:string,fallback?:string})}
---@field keymap {set:fun(keys:string,action:string|fun(ctx:OverShellContext)),get:fun(command:string):string?}
---@field companion {open:fun(request:OverShellCompanion)}
---@field on fun(event:string, callback:fun(event:OverShellContext))
---@field open fun(request:OverShellOpen)
---@field smart fun(request:OverShellSmartOpen)
---@field manage fun(request:{block?:string,action:string,to?:string,direction?:string,size?:string,path?:string,url?:string,data?:table,content?:table,width?:integer,height?:integer,html?:string,text?:string,preserve?:boolean,event?:string,key?:string,app?:string,activate?:boolean,line?:integer,column?:integer,before?:string,after?:string})
---@field pick fun(request:OverShellPicker)
---@field feedback fun(request:{text?:string,history?:boolean}) Opens a confirmation editor or this conversation's history.
---@field task fun(id:string)
---@field project fun(id:string)
---@field notify fun(message:string)
---@field ui OverShellUi
overshell = {}
