using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Web.Mvc;

namespace OMWeb.Models.Workflow
{
    public static class WorkflowEvents
    {
        public const string Submitted = "Submitted";
        public const string StepApproved = "StepApproved";
        public const string Approved = "Approved";
        public const string Rejected = "Rejected";
        public const string Returned = "Returned";
        public const string Referred = "Referred";
        public const string Resubmitted = "Resubmitted";
    }

    public class WorkflowEventArgs
    {
        public int EquipmentTypeID { get; set; }
        public int CompanyID { get; set; }
        public int FormID { get; set; }
        public int DocumentID { get; set; }
        public int UserID { get; set; }
        public string EventName { get; set; }
    }

    public static class WorkflowHooks
    {
        private static readonly object Sync = new object();
        private static readonly Dictionary<int, List<Action<WorkflowEventArgs>>> Handlers = new Dictionary<int, List<Action<WorkflowEventArgs>>>();

        public static void Register(int FormID, Action<WorkflowEventArgs> handler)
        {
            if (handler == null) { return; }
            lock (Sync)
            {
                List<Action<WorkflowEventArgs>> list;
                if (!Handlers.TryGetValue(FormID, out list)) { list = new List<Action<WorkflowEventArgs>>(); Handlers[FormID] = list; }
                list.Add(handler);
            }
        }

        public static void Raise(WorkflowEventArgs e)
        {
            List<Action<WorkflowEventArgs>> list;
            lock (Sync)
            {
                if (!Handlers.TryGetValue(e.FormID, out list)) { return; }
                list = list.ToList();
            }
            foreach (var h in list)
            {
                try { h(e); } catch { }
            }
        }
    }

    public static class WorkflowGuardCache
    {
        private static readonly object Sync = new object();
        private static readonly Dictionary<int, Tuple<DateTime, IList<WorkflowGuardRow>>> Cache = new Dictionary<int, Tuple<DateTime, IList<WorkflowGuardRow>>>();

        public static IList<WorkflowGuardRow> Get(int EquipmentTypeID, int CompanyID)
        {
            lock (Sync)
            {
                Tuple<DateTime, IList<WorkflowGuardRow>> hit;
                if (Cache.TryGetValue(CompanyID, out hit) && hit.Item1 > DateTime.UtcNow) { return hit.Item2; }
            }
            IList<WorkflowGuardRow> rows;
            try { rows = new WorkflowEngine().IGuardConfig(EquipmentTypeID, CompanyID); }
            catch { rows = new List<WorkflowGuardRow>(); }
            lock (Sync) { Cache[CompanyID] = Tuple.Create(DateTime.UtcNow.AddSeconds(60), rows); }
            return rows;
        }

        public static bool InList(string list, string item)
        {
            if (string.IsNullOrWhiteSpace(list) || string.IsNullOrWhiteSpace(item)) { return false; }
            return list.Split(',').Any(g => string.Equals(g.Trim(), item.Trim(), StringComparison.OrdinalIgnoreCase));
        }

        public static WorkflowGuardRow Match(int EquipmentTypeID, int CompanyID, string Controller, string Action, bool IndexPage, Func<string, string> Query = null)
        {
            if (string.IsNullOrWhiteSpace(Controller)) { return null; }
            var rows = Get(EquipmentTypeID, CompanyID).Where(r => string.Equals(r.Controller, Controller, StringComparison.OrdinalIgnoreCase)).ToList();
            if (rows.Count == 0) { return null; }
            if (rows.Any(r => !string.IsNullOrWhiteSpace(r.DocActions)))
            {
                rows = IndexPage
                    ? rows.Where(r => string.Equals(r.ListAction, Action, StringComparison.OrdinalIgnoreCase)).ToList()
                    : rows.Where(r => InList(r.DocActions, Action)).ToList();
            }
            else if (rows.Count > 1)
            {
                // several screens share the controller (InteractiveMap: Index + Display): the page's own action decides
                var own = rows.Where(r => string.Equals(r.ListAction, Action, StringComparison.OrdinalIgnoreCase)).ToList();
                if (own.Count > 0) { rows = own; }
            }
            if (rows.Count <= 1 || Query == null) { return rows.FirstOrDefault(); }
            var exact = rows.Where(r => QueryFits(r.RouteQuery, Query)).ToList();
            if (exact.Count > 0) { return exact[0]; }
            return rows.FirstOrDefault(r => QueryKeys(r.RouteQuery).Count == 0) ?? rows[0];
        }

        // The workflow row of a screen opened from the menu that is not a list and not an entry form
        // (display, report, dashboard ...): the page itself is what gets approved.
        public static WorkflowGuardRow MatchScreen(int EquipmentTypeID, int CompanyID, string Controller, string Action, Func<string, string> Query)
        {
            if (string.IsNullOrWhiteSpace(Controller) || string.IsNullOrWhiteSpace(Action)) { return null; }
            if (Regex.IsMatch(Action, "Create|Edit|Add|New", RegexOptions.IgnoreCase)) { return null; }
            // an Index page is a list whose records are submitted one by one, unless nothing opens a record there
            bool index = Action.StartsWith("Index", StringComparison.OrdinalIgnoreCase);
            if (index && HasRecordPage(Controller)) { return null; }
            var rows = Get(EquipmentTypeID, CompanyID).Where(r => string.Equals(r.Controller, Controller, StringComparison.OrdinalIgnoreCase)
                && string.Equals(r.ListAction, Action, StringComparison.OrdinalIgnoreCase)
                && (!index || string.IsNullOrWhiteSpace(r.DocActions))).ToList();
            return rows.FirstOrDefault(r => QueryFits(r.RouteQuery, Query)) ?? rows.FirstOrDefault(r => QueryKeys(r.RouteQuery).Count == 0);
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, bool> RecordPages = new System.Collections.Concurrent.ConcurrentDictionary<string, bool>(StringComparer.OrdinalIgnoreCase);

        private static bool HasRecordPage(string Controller)
        {
            return RecordPages.GetOrAdd(Controller, c => ControllerActions(c).Any(a =>
                Regex.IsMatch(a, "Create|Edit|Detail|Update|Open|Manage", RegexOptions.IgnoreCase)
                && !Regex.IsMatch(a, "^(Get|Rpt|Load|Print|Select|Search|Save|Delete|Fill|Check|Export)", RegexOptions.IgnoreCase)));
        }

        // Document number of a screen that has no record: fixed for the same screen with the same
        // filters in its address, and above 1,000,000,000 so it never meets a real record id.
        public static int ScreenDocument(int FormID, int CompanyID, System.Collections.Specialized.NameValueCollection Query)
        {
            var skip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "LoginCompanyID", "FromNotifications", "OnlyView", "wfInst", "_" };
            var parts = new List<string>();
            foreach (string k in Query.AllKeys)
            {
                string v = (Query[k] ?? "").Trim();
                if (string.IsNullOrEmpty(k) || skip.Contains(k) || v.Length == 0 || v == "0") { continue; }
                if (string.Equals(k, "CompanyID", StringComparison.OrdinalIgnoreCase) && v == CompanyID.ToString()) { continue; }
                parts.Add(k.ToLowerInvariant() + "=" + v.ToLowerInvariant());
            }
            if (parts.Count == 0) { return 1000000000 + FormID; }
            parts.Sort(StringComparer.Ordinal);
            uint h = 2166136261;
            unchecked { foreach (char ch in string.Join("&", parts)) { h = (h ^ ch) * 16777619; } }
            return 1100000000 + (int)(h % 1000000000);
        }

        private static readonly HashSet<string> QuerySkip = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "LoginCompanyID", "CompanyID", "id", "OnlyView", "FromNotifications" };

        public static Dictionary<string, string> QueryKeys(string RouteQuery)
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(RouteQuery)) { return d; }
            foreach (string part in RouteQuery.Split('#')[0].Split('&'))
            {
                int i = part.IndexOf('=');
                if (i <= 0) { continue; }
                string k = part.Substring(0, i).Trim();
                if (k.Length == 0 || QuerySkip.Contains(k)) { continue; }
                d[k] = System.Web.HttpUtility.UrlDecode(part.Substring(i + 1)).Trim();
            }
            return d;
        }

        private static bool QueryFits(string RouteQuery, Func<string, string> Query)
        {
            var keys = QueryKeys(RouteQuery);
            if (keys.Count == 0) { return false; }
            return keys.All(k => string.Equals((Query(k.Key) ?? "").Trim(), k.Value, StringComparison.OrdinalIgnoreCase));
        }

        public static void Invalidate(int CompanyID)
        {
            lock (Sync) { Cache.Remove(CompanyID); }
        }

        public static void LearnIdParam(int EquipmentTypeID, int CompanyID, int FormID, string Controller, string IdParam)
        {
            if (FormID <= 0 || string.IsNullOrWhiteSpace(IdParam) || string.IsNullOrWhiteSpace(Controller)) { return; }
            var row = Get(EquipmentTypeID, CompanyID).FirstOrDefault(r => r.FormID == FormID);
            if (row != null && string.Equals(row.IdParam, IdParam, StringComparison.OrdinalIgnoreCase)) { return; }
            try { new WorkflowEngine().SaveFormIdParam(EquipmentTypeID, CompanyID, FormID, Controller, IdParam); } catch { }
        }

        public static IList<string> ControllerActions(string Controller)
        {
            List<string> names = new List<string>();
            if (string.IsNullOrWhiteSpace(Controller)) { return names; }
            Type[] all;
            try { all = typeof(WorkflowGuardCache).Assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { all = ex.Types.Where(x => x != null).ToArray(); }
            Type t = all
                .FirstOrDefault(x => x != null && typeof(Controller).IsAssignableFrom(x) && !x.IsAbstract
                    && string.Equals(x.Name, Controller + "Controller", StringComparison.OrdinalIgnoreCase));
            if (t == null) { return names; }
            foreach (MethodInfo m in t.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly))
            {
                try
                {
                    if (m.IsSpecialName || !typeof(ActionResult).IsAssignableFrom(m.ReturnType) && !m.ReturnType.Name.StartsWith("Task")) { continue; }
                    if (m.GetCustomAttributes(typeof(NonActionAttribute), true).Length > 0) { continue; }
                    var an = m.GetCustomAttributes(typeof(ActionNameAttribute), true).FirstOrDefault() as ActionNameAttribute;
                    string n = an != null ? an.Name : m.Name;
                    if (!names.Contains(n, StringComparer.OrdinalIgnoreCase)) { names.Add(n); }
                }
                catch { }
            }
            names.Sort(StringComparer.OrdinalIgnoreCase);
            return names;
        }
    }

    public class WorkflowLockGuardAttribute : ActionFilterAttribute
    {
        private static readonly Regex ReadPrefix = new Regex("^(Get|Load|Select|Search|Find|Fill|Check|Rpt|Print|Export|Index|Details|View|Show|Display|Download|List|Validate|Is|Has|Count|Read|Bind|Refresh|Preview)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex Mutation = new Regex("(Save|Create|Edit|Update|Delete|Remove|Add|Insert|Upload|Attach|Import|Submit|Post|Set|Change|Close|Cancel|Withdraw|Issue|Transfer|Receive|Return|Confirm|Complete|Assign|Move|Copy|Duplicate|Clear|Reset|Store|Write|Deduct|Pull|Dispense|Consume)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex DeleteName = new Regex("(Delete|Remove)", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly HashSet<string> SkipControllers = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Workflow", "Home", "Account", "Login" };

        private static int ToInt(object v)
        {
            if (v == null) { return 0; }
            if (v is int) { return (int)v; }
            if (v is long) { return (int)(long)v; }
            int r;
            return int.TryParse(Convert.ToString(v), out r) ? r : 0;
        }

        public static int FindValue(ActionExecutingContext ctx, string name)
        {
            if (string.IsNullOrWhiteSpace(name)) { return 0; }
            foreach (var kv in ctx.ActionParameters)
            {
                if (string.Equals(kv.Key, name, StringComparison.OrdinalIgnoreCase))
                {
                    int v = ToInt(kv.Value);
                    if (v > 0) { return v; }
                }
            }
            foreach (var kv in ctx.ActionParameters)
            {
                if (kv.Value == null) { continue; }
                Type t = kv.Value.GetType();
                if (t.IsPrimitive || t == typeof(string) || t == typeof(decimal) || t == typeof(DateTime)) { continue; }
                PropertyInfo p = t.GetProperty(name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase);
                if (p != null && p.GetIndexParameters().Length == 0)
                {
                    int v = 0;
                    try { v = ToInt(p.GetValue(kv.Value, null)); } catch { }
                    if (v > 0) { return v; }
                }
            }
            int rv = ToInt(ctx.RouteData.Values[name]);
            if (rv > 0) { return rv; }
            var req = ctx.HttpContext.Request;
            try
            {
                string[] keys = req.Unvalidated.Form.AllKeys.Concat(req.Unvalidated.QueryString.AllKeys).ToArray();
                foreach (string k in keys)
                {
                    if (k == null) { continue; }
                    string leaf = k.Contains(".") ? k.Substring(k.LastIndexOf('.') + 1) : k;
                    if (!string.Equals(leaf, name, StringComparison.OrdinalIgnoreCase)) { continue; }
                    int v = ToInt(req.Unvalidated.Form[k] ?? req.Unvalidated.QueryString[k]);
                    if (v > 0) { return v; }
                }
            }
            catch { }
            return 0;
        }

        private static void Block(ActionExecutingContext ctx, string message)
        {
            var req = ctx.HttpContext.Request;
            bool ajax = req.IsAjaxRequest() || (req.AcceptTypes != null && req.AcceptTypes.Any(a => a != null && a.IndexOf("json", StringComparison.OrdinalIgnoreCase) >= 0));
            if (ajax)
            {
                ctx.HttpContext.Response.TrySkipIisCustomErrors = true;
                ctx.HttpContext.Response.StatusCode = 423;
                ctx.HttpContext.Response.AddHeader("X-Workflow-Block", "1");
                ctx.Result = new JsonResult { Data = new { success = 0, Success = false, blocked = true, message = message }, JsonRequestBehavior = JsonRequestBehavior.AllowGet };
                return;
            }
            bool ar = System.Threading.Thread.CurrentThread.CurrentUICulture.TwoLetterISOLanguageName == "ar";
            string msg = System.Web.HttpUtility.HtmlEncode(message);
            ctx.Result = new ContentResult
            {
                ContentType = "text/html",
                ContentEncoding = System.Text.Encoding.UTF8,
                Content = "<!DOCTYPE html><html dir=\"" + (ar ? "rtl" : "ltr") + "\"><head><meta charset=\"utf-8\"><title>" + msg + "</title></head>"
                    + "<body style=\"font-family:Tahoma,Arial,sans-serif;display:flex;align-items:center;justify-content:center;height:90vh;margin:0\">"
                    + "<div style=\"border:1px solid #f0ad4e;background:#fff8e6;color:#8a5a00;padding:24px 32px;border-radius:6px;font-size:18px;text-align:center\">" + msg
                    + "<div style=\"margin-top:16px\"><a href=\"javascript:history.back()\">&#8592;</a></div></div></body></html>"
            };
        }

        public override void OnActionExecuting(ActionExecutingContext filterContext)
        {
            try
            {
                if (filterContext.IsChildAction) { return; }
                string ctl = filterContext.ActionDescriptor.ControllerDescriptor.ControllerName ?? "";
                string act = filterContext.ActionDescriptor.ActionName ?? "";
                if (SkipControllers.Contains(ctl)) { return; }
                var user = filterContext.HttpContext.Session == null ? null : filterContext.HttpContext.Session["UserProfile"] as OMWeb.Models.Users;
                if (user == null) { return; }

                int company = ToInt(filterContext.ActionParameters.ContainsKey("LoginCompanyID") ? filterContext.ActionParameters["LoginCompanyID"] : null);
                if (company <= 0) { company = user.LoginCompanyID; }

                string method = filterContext.HttpContext.Request.HttpMethod ?? "GET";
                bool isRead = ReadPrefix.IsMatch(act);
                bool isMutation = !isRead && ((string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase) && Mutation.IsMatch(act)) || DeleteName.IsMatch(act));

                var config = WorkflowGuardCache.Get(user.LoginEquipmentType, company);
                if (config.Count == 0) { return; }
                WorkflowEngine eng = new WorkflowEngine();

                if (isMutation)
                {
                    int pf = FindValue(filterContext, "FormID");
                    int pd = FindValue(filterContext, "DocumentID");
                    if (pf > 0 && pd > 0 && config.Any(r => r.FormID == pf))
                    {
                        int ps = eng.DocStatus(user.LoginEquipmentType, company, pf, pd);
                        bool canEdit = false;
                        if (ps == 1 || ps == 4)
                        {
                            var rt = eng.StepRights(user.LoginEquipmentType, company, user.UserID, 0, pf, pd);
                            canEdit = rt.IsReturnedToMe == 1 || (rt.IsAssignee == 1 && (rt.AllowEdit == 1 || rt.RequireAttachment == 1 || !string.IsNullOrWhiteSpace(rt.RequiredFields)));
                        }
                        if (((ps == 1 || ps == 4) && !canEdit) || ps == 2) { Block(filterContext, OMWeb.Content.Texts.Maintenance2.WfDocLocked); return; }
                    }
                }

                var rows = config.Where(r => string.Equals(r.Controller, ctl, StringComparison.OrdinalIgnoreCase)).ToList();
                if (rows.Count == 0) { return; }
                foreach (var row in rows)
                {
                    bool gated = !string.IsNullOrWhiteSpace(row.GatedActions)
                        && row.GatedActions.Split(',').Any(g => string.Equals(g.Trim(), act, StringComparison.OrdinalIgnoreCase));
                    if (!gated && !isMutation) { continue; }
                    if (!gated && !string.IsNullOrWhiteSpace(row.GuardActions) && !WorkflowGuardCache.InList(row.GuardActions, act)) { continue; }

                    string key = string.IsNullOrWhiteSpace(row.IdParam) ? "id" : row.IdParam;
                    int doc = FindValue(filterContext, key);
                    if (doc <= 0 && !string.IsNullOrWhiteSpace(row.KeyColumn)) { doc = FindValue(filterContext, row.KeyColumn); }
                    if (doc <= 0) { continue; }

                    int status = eng.DocStatus(user.LoginEquipmentType, company, row.FormID, doc);
                    bool stepAllowed = false, stepEdit = false;
                    if (status == 4)
                    {
                        var rr = eng.StepRights(user.LoginEquipmentType, company, user.UserID, 0, row.FormID, doc);
                        if (rr.IsReturnedToMe == 1) { continue; }
                    }
                    if (status == 1)
                    {
                        var rt = eng.StepRights(user.LoginEquipmentType, company, user.UserID, 0, row.FormID, doc);
                        if (rt.IsAssignee == 1)
                        {
                            stepAllowed = !string.IsNullOrWhiteSpace(rt.AllowedActions)
                                && rt.AllowedActions.Split(',').Any(g => string.Equals(g.Trim(), act, StringComparison.OrdinalIgnoreCase));
                            stepEdit = rt.AllowEdit == 1 || !string.IsNullOrWhiteSpace(rt.RequiredFields);
                        }
                    }
                    if (gated)
                    {
                        if (status != 2 && !stepAllowed) { Block(filterContext, OMWeb.Content.Texts.Maintenance2.WfActionNeedsApproval); return; }
                        continue;
                    }
                    if (stepAllowed || (status == 1 && stepEdit)) { continue; }
                    if (status == 1 || status == 2 || status == 4) { Block(filterContext, OMWeb.Content.Texts.Maintenance2.WfDocLocked); return; }
                }
            }
            catch
            {
            }
        }
    }
}
