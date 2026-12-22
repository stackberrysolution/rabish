using OMWeb.Models;
using OMWeb.Models.Workflow;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web;
using System.Web.Mvc;
using System.Web.Script.Serialization;

namespace OMWeb.Controllers
{
    public class WorkflowController : Base
    {
        private const int SetupFormEndUser = 1224;
        private const int SetupFormMainUser = 1228;

        private int LoginCompanyID { get { return Session["UserProfile"] == null ? 0 : ((OMWeb.Models.Users)(Session["UserProfile"])).LoginCompanyID; } }
        private int LoginEquipmentType { get { return Session["UserProfile"] == null ? 0 : ((OMWeb.Models.Users)(Session["UserProfile"])).LoginEquipmentType; } }
        private int LoginUserID { get { return Session["UserProfile"] == null ? 0 : ((OMWeb.Models.Users)(Session["UserProfile"])).UserID; } }
        private string LoginUserName { get { return Session["UserProfile"] == null ? "" : ((OMWeb.Models.Users)(Session["UserProfile"])).UserName; } }
        private int ISEndUser { get { return Session["UserProfile"] == null ? 0 : ((OMWeb.Models.Users)(Session["UserProfile"])).ISEndUser; } }
        private int SetupFormID { get { return ISEndUser == 0 ? SetupFormMainUser : SetupFormEndUser; } }

        public static string FormTitle(string FormNameE, string FormNameA)
        {
            bool ar = System.Threading.Thread.CurrentThread.CurrentUICulture.TwoLetterISOLanguageName == "ar";
            if (ar && !string.IsNullOrWhiteSpace(FormNameA)) { return FormNameA.Trim(); }
            return FormTitle(FormNameE);
        }

        public static string FormTitle(string FormNameE)
        {
            if (string.IsNullOrWhiteSpace(FormNameE)) { return ""; }
            int i = FormNameE.IndexOf('-');
            if (i <= 0 || i >= FormNameE.Length - 1) { return FormNameE.Trim(); }
            bool ar = System.Threading.Thread.CurrentThread.CurrentUICulture.TwoLetterISOLanguageName == "ar";
            return (ar ? FormNameE.Substring(i + 1) : FormNameE.Substring(0, i)).Trim();
        }

        // Cluster company (TBLCompany.IsCluster): the approver list shows only that company's own users.
        private IList<Users> ClusterOwnUsers(IList<Users> users, int CompanyID)
        {
            if (users == null || CompanyID <= 0) { return users; }
            bool isCluster = false;
            try { isCluster = new WorkflowEngine().CompanyCluster(LoginEquipmentType, CompanyID).IsCluster == 1; } catch { isCluster = false; }
            return isCluster ? users.Where(u => u.LoginCompanyID == CompanyID).ToList() : users;
        }

        public ActionResult Setup()
        {
            AuthoritiesForIndex(SetupFormID);
            ViewData["ISEndUser"] = ISEndUser;
            ViewBag.AuthFormID = SetupFormID;
            ViewBag.LoginCompanyID = LoginCompanyID;

            Users UsersRepo = new Users();
            IList<Users> IUsers = ClusterOwnUsers(UsersRepo.IUsers<Users>(LoginCompanyID, LoginEquipmentType), LoginCompanyID);
            IUsers.Insert(0, new Users { UserID = 0, UserName = "--Please Select--" });
            List<SelectListItem> userItems = IUsers.Select(u => new SelectListItem { Value = u.UserID.ToString(), Text = u.UserName }).ToList();
            List<SelectListItem> companyItems = new List<SelectListItem>();
            try
            {
                foreach (WorkflowCompanyItem c in new WorkflowEngine().ICompanies(LoginEquipmentType, LoginCompanyID, LoginUserID))
                {
                    companyItems.Add(new SelectListItem { Value = c.CompanyID.ToString(), Text = c.CompanyName });
                }
            }
            catch { }
            if (!companyItems.Any(c => c.Value == LoginCompanyID.ToString())) { companyItems.Insert(0, new SelectListItem { Value = LoginCompanyID.ToString(), Text = LoginCompanyID.ToString() }); }
            ViewBag.CompanyList = companyItems;
            ViewBag.UserList = new SelectList(userItems, "Value", "Text");
            return View();
        }

        [HttpGet]
        public JsonResult GetScreens(int ModuleID, int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            WorkflowEngine eng = new WorkflowEngine();
            List<object> list = new List<object>();
            foreach (var s in eng.IScreens(LoginEquipmentType, CompanyID, ModuleID))
            {
                list.Add(new { id = s.FormID, text = FormTitle(s.FormNameE, s.FormNameA), lvl = s.Lvl, steps = s.StepCount, group = s.IsGroup });
            }
            return Json(new { data = list }, JsonRequestBehavior.AllowGet);
        }

        [HttpPost]
        public JsonResult StatusList(int FormID, string Ids, int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            List<string> clean = new List<string>();
            foreach (string p in (Ids ?? "").Split(','))
            {
                int v;
                if (int.TryParse(p.Trim(), out v) && v > 0 && clean.Count < 1000) { clean.Add(v.ToString()); }
            }
            if (FormID <= 0) { return Json(new { data = new object[0] }); }
            WorkflowEngine eng = new WorkflowEngine();
            IList<WorkflowListStatusRow> rows = eng.IStatusList(LoginEquipmentType, CompanyID, FormID, LoginUserID, string.Join(",", clean));
            return Json(new { data = rows, allowPrint = eng.AllowPrintBeforeApproval(LoginEquipmentType, CompanyID, FormID) });
        }

        [HttpGet]
        public JsonResult GetMenuTree()
        {
            HashSet<int> allowed = new HashSet<int>();
            try
            {
                var auth = new OMWeb.Models.Authorities.Authority();
                foreach (var a in auth.IAuthority<OMWeb.Models.Authorities.Authority>(LoginUserID, OMWeb.Models.clsGlobal.GlobalSystemTypeID))
                {
                    allowed.Add(a.FormID);
                }
            }
            catch { }
            List<string> files = new List<string>();
            if (ISEndUser == 1) { files.Add(Server.MapPath("~/Views/Shared/_LayoutEndUser.cshtml")); }
            else
            {
                files.Add(Server.MapPath("~/Views/Shared/_Layout.cshtml"));
                files.Add(Server.MapPath("~/Views/Shared/_LayoutMain.cshtml"));
            }
            bool isAdmin = Session["UserProfile"] != null && ((OMWeb.Models.Users)Session["UserProfile"]).AdminUser;
            if (isAdmin) { files.Add(Server.MapPath(ISEndUser == 1 ? "~/Views/Shared/_Layout.cshtml" : "~/Views/Shared/_LayoutEndUser.cshtml")); }
            if (isAdmin && ISEndUser == 1) { files.Add(Server.MapPath("~/Views/Shared/_LayoutMain.cshtml")); }
            Dictionary<int, string> moduleOf = new Dictionary<int, string>();
            Dictionary<int, int> topOf = new Dictionary<int, int>();
            try
            {
                foreach (var f in new WorkflowEngine().IFormModules(LoginEquipmentType, LoginCompanyID)) { moduleOf[f.FormID] = FormTitle(f.TopNameE, f.TopNameA); topOf[f.FormID] = f.TopID; }
            }
            catch { }
            List<WorkflowMenuModule> mods = WorkflowMenu.Build(files, isAdmin ? null : allowed, moduleOf);
            // TBLForms names its modules differently from the sidebar (often English only), so tie each
            // one to the sidebar module that holds its screens instead of listing the module twice
            List<WorkflowMenuModule> menu = new List<WorkflowMenuModule>();
            Dictionary<int, string> menuNameOf = new Dictionary<int, string>();
            try
            {
                string[] layouts = { "_Layout", "_LayoutMain", "_LayoutEndUser" };
                menu = WorkflowMenu.Build(layouts.Select(l => Server.MapPath("~/Views/Shared/" + l + ".cshtml")), null, moduleOf);
                menuNameOf = WorkflowMenu.ModuleNames(menu, topOf);
            }
            catch { }
            try
            {
                HashSet<int> listed = new HashSet<int>(mods.SelectMany(m => m.nodes).Where(n => !n.group).Select(n => n.id));
                IList<WorkflowLinkedFormRow> linked = new WorkflowEngine().ILinkedForms(LoginEquipmentType, LoginCompanyID);
                foreach (WorkflowMenuNode n in mods.SelectMany(m => m.nodes).Where(n => !n.group && string.IsNullOrWhiteSpace(n.name)))
                {
                    WorkflowLinkedFormRow own = linked.FirstOrDefault(f => f.FormID == n.id);
                    n.name = own != null ? FormTitle(own.FormNameE, own.FormNameA) : n.url;
                }
                foreach (var f in linked)
                {
                    if (listed.Contains(f.FormID) || (!isAdmin && !allowed.Contains(f.FormID))) { continue; }
                    if (!isAdmin && (ISEndUser == 1 ? f.InEndUserModule != 1 : f.InEndUserModule == 1)) { continue; }
                    string path = (f.FAVurl ?? "").Split('?', '#')[0].TrimEnd('/');
                    if (MenuRoute(path) == null) { continue; }
                    string mod = FormTitle(f.TopNameE, f.TopNameA);
                    int top;
                    string menuName;
                    if (!menu.Any(m => string.Equals(m.name, mod, StringComparison.CurrentCultureIgnoreCase))
                        && topOf.TryGetValue(f.FormID, out top) && menuNameOf.TryGetValue(top, out menuName)) { mod = menuName; }
                    if (string.IsNullOrWhiteSpace(mod)) { mod = OMWeb.Content.Texts.Maintenance2.WfOtherScreens; }
                    WorkflowMenuModule target = mods.FirstOrDefault(m => string.Equals(m.name, mod, StringComparison.CurrentCultureIgnoreCase));
                    if (target == null) { target = new WorkflowMenuModule { name = mod, header = "", nodes = new List<WorkflowMenuNode>() }; mods.Add(target); }
                    target.nodes.Add(new WorkflowMenuNode { id = f.FormID, name = FormTitle(f.FormNameE, f.FormNameA), url = path, lvl = 1 });
                    listed.Add(f.FormID);
                }
            }
            catch { }
            return Json(new { modules = mods }, JsonRequestBehavior.AllowGet);
        }

        [HttpGet]
        public JsonResult GetConfigured(int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            return Json(new { data = new WorkflowEngine().IConfigured(LoginEquipmentType, CompanyID) }, JsonRequestBehavior.AllowGet);
        }

        [HttpGet]
        public JsonResult NotifyTypes()
        {
            IList<WorkflowNotifyTypeRow> rows;
            try { rows = new WorkflowEngine().INotifyTypes(LoginEquipmentType, LoginCompanyID, LoginUserID); }
            catch (Exception) { rows = new List<WorkflowNotifyTypeRow>(); }
            return Json(new { data = rows }, JsonRequestBehavior.AllowGet);
        }

        [HttpGet]
        public JsonResult GetSetup(int FormID, int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            WorkflowEngine eng = new WorkflowEngine();
            IList<WorkflowSetupRow> rows = eng.ISetup(LoginEquipmentType, CompanyID, FormID, false);
            WorkflowFormSettingRow st = eng.FormSetting(LoginEquipmentType, CompanyID, FormID);
            WorkflowFormExtraRow fx = eng.FormExtra(LoginEquipmentType, CompanyID, FormID);
            return Json(new { data = rows, mode = fx.WorkflowMode, settingsUrl = fx.SettingsUrl ?? "", enabled = rows.Count > 0 && st.IsEnabled, allowPrint = st.AllowPrintBeforeApproval, gatedActions = st.GatedActions ?? "", hookProc = st.HookProc ?? "", notifyTypeID = st.NotifyTypeID > 0 ? st.NotifyTypeID : 560, notifyTemplate = st.NotifyTemplate ?? "" }, JsonRequestBehavior.AllowGet);
        }

        [HttpGet]
        public JsonResult GetRuleOptions(string MenuUrl = null, int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            string[] route = MenuRoute(MenuUrl);
            IList<string> actions = route == null ? new List<string>() : WorkflowGuardCache.ControllerActions(route[0]);
            List<string> procs = new List<string>();
            try { foreach (var p in new WorkflowEngine().IHookProcs(LoginEquipmentType, CompanyID)) { procs.Add(p.ProcName); } } catch { }
            return Json(new { actions = actions, procs = procs }, JsonRequestBehavior.AllowGet);
        }

        [HttpPost]
        public JsonResult SaveSetupItem(int SetupID, int FormID, int StepOrder, string StepName, int ApproverUserID, string ApproverName, bool IsActive)
        {
            WorkflowEngine eng = new WorkflowEngine();
            int id = eng.SaveSetup(LoginEquipmentType, LoginCompanyID, LoginUserID, SetupID, FormID, StepOrder, StepName, ApproverUserID, ApproverName, IsActive);
            return Json(new { success = id > 0 ? 1 : 0, id = id });
        }

        [HttpPost]
        public JsonResult DeleteSetupItem(int SetupID, int FormID)
        {
            WorkflowEngine eng = new WorkflowEngine();
            int id = eng.SaveSetup(LoginEquipmentType, LoginCompanyID, LoginUserID, SetupID, FormID, 0, null, 0, null, false, true);
            return Json(new { success = id > 0 ? 1 : 0 });
        }

        private class ChainRow
        {
            public int StepOrder { get; set; }
            public string StepName { get; set; }
            public int ApproverUserID { get; set; }
            public int ApproverCompanyID { get; set; }
            public string ApproverName { get; set; }
            public bool IsActive { get; set; }
            public bool CanApprove { get; set; }
            public bool CanComment { get; set; }
            public bool CanView { get; set; }
            public WorkflowStepOptions Options { get; set; }
        }

        [HttpPost]
        public JsonResult SaveChain(int FormID, string ChainJson, string MenuUrl = null, bool AllowPrint = true, string GatedActions = null, string HookProc = null, bool Enabled = true, int Mode = 1, string SettingsUrl = null, int NotifyTypeID = 0, string NotifyTemplate = null)
        {
            List<ChainRow> rows = string.IsNullOrWhiteSpace(ChainJson)
                ? new List<ChainRow>()
                : new JavaScriptSerializer().Deserialize<List<ChainRow>>(ChainJson) ?? new List<ChainRow>();

            WorkflowEngine eng = new WorkflowEngine();
            eng.DeleteByForm(LoginEquipmentType, LoginCompanyID, LoginUserID, FormID);
            string gated = string.Join(",", (GatedActions ?? "").Split(',')
                .Select(a => a.Trim()).Where(a => a.Length > 0 && a.Length <= 100 && a.All(ch => char.IsLetterOrDigit(ch) || ch == '_')).Distinct());
            string hook = string.IsNullOrWhiteSpace(HookProc) ? null : HookProc.Trim();
            eng.SaveFormSetting(LoginEquipmentType, LoginCompanyID, FormID, AllowPrint, gated.Length > 0 ? gated : null, hook);
            try { eng.SaveFormNotify(LoginEquipmentType, LoginCompanyID, FormID, NotifyTypeID, NotifyTemplate); } catch (Exception) { /* WorkflowV4_NotifyNote.sql not applied yet */ }
            string[] route = MenuRoute(MenuUrl);
            if (route != null) { eng.SaveFormRoute(LoginEquipmentType, LoginCompanyID, FormID, route[0], route[1]); }
            try { AutoMapForTemplate(eng, FormID, route != null ? route[0] : null, NotifyTemplate); } catch (Exception) { }
            foreach (var r in rows)
            {
                int src = r.Options == null ? 1 : r.Options.ApproverSource;
                if (r.ApproverUserID == 0 && (src < 2 || src > 5)) { continue; }
                if (src == 2 && (r.Options.ApproverField ?? "").Any(ch => !char.IsLetterOrDigit(ch) && ch != '_')) { r.Options.ApproverField = null; }
                int sid = eng.SaveSetup(LoginEquipmentType, LoginCompanyID, LoginUserID, 0, FormID,
                    r.StepOrder > 0 ? r.StepOrder : 1, r.StepName, r.ApproverUserID, r.ApproverName, r.IsActive,
                    false, r.CanApprove, r.CanComment, r.CanView);
                eng.SaveSetupCompany(LoginEquipmentType, LoginCompanyID, sid, r.ApproverUserID > 0 && r.ApproverCompanyID > 0 ? r.ApproverCompanyID : 0);
                if (r.Options != null)
                {
                    r.Options.AllowedActions = CleanList(r.Options.AllowedActions);
                    r.Options.RequiredFields = CleanList(r.Options.RequiredFields);
                    r.Options.OnApproveProc = string.IsNullOrWhiteSpace(r.Options.OnApproveProc) ? null : r.Options.OnApproveProc.Trim();
                    if (MenuRoute(r.Options.TargetUrl) == null) { r.Options.TargetUrl = null; r.Options.TargetFormID = 0; if (r.Options.StepType == 2) { r.Options.StepType = 1; } }
                    string idp = (r.Options.TargetIdParam ?? "").Trim();
                    r.Options.TargetIdParam = r.Options.TargetUrl != null && idp.Length > 0 && idp.Length <= 100 && idp.All(ch => char.IsLetterOrDigit(ch) || ch == '_') ? idp : null;
                    eng.SaveSetupExt(LoginEquipmentType, LoginCompanyID, sid, r.Options);
                    eng.SaveSetupRouting(LoginEquipmentType, LoginCompanyID, sid, r.Options);
                    eng.SaveSetupCycle(LoginEquipmentType, LoginCompanyID, sid, r.Options);
                    try { eng.SaveSetupNoteFlag(LoginEquipmentType, LoginCompanyID, sid, r.Options.NoteInNotify); } catch (Exception) { /* WorkflowV4_NotifyNote.sql not applied yet */ }
                }
            }
            eng.SetEnabled(LoginEquipmentType, LoginCompanyID, FormID, Enabled);
            string surl = string.IsNullOrWhiteSpace(SettingsUrl) ? null : SettingsUrl.Trim();
            if (surl != null && !Url.IsLocalUrl(surl)) { surl = null; }
            eng.SaveFormMode(LoginEquipmentType, LoginCompanyID, FormID, Mode, surl);
            return Json(new { success = 1 });
        }

        [HttpPost]
        public JsonResult Submit(int FormID, int DocumentID, int LoginCompanyID = 0, string DocUrl = null)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            WorkflowEngine eng = new WorkflowEngine();
            int inst = eng.Submit(LoginEquipmentType, CompanyID, FormID, DocumentID, LoginUserID, SafeDocUrl(DocUrl));
            return Json(new { success = 1, instanceID = inst });
        }

        [HttpPost]
        public JsonResult Act(int InstanceID, int Decision, string Note, int LoginCompanyID = 0, int TargetUserID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            WorkflowEngine eng = new WorkflowEngine();
            int result = eng.Act(LoginEquipmentType, CompanyID, InstanceID, Decision, Note, LoginUserID, LoginUserName, TargetUserID);
            return Json(new { success = result >= 0 ? 1 : 0, result = result, missing = eng.LastMissing ?? new List<string>() });
        }

        [HttpGet]
        public JsonResult UserList(int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            IList<Users> users = new Users().IUsers<Users>(CompanyID, LoginEquipmentType);
            return Json(new { data = users.Where(u => u.UserID > 0 && u.UserID != LoginUserID).Select(u => new { id = u.UserID, text = u.UserName }) }, JsonRequestBehavior.AllowGet);
        }

        [HttpGet]
        public JsonResult CompanyUsers(int CompanyID)
        {
            if (CompanyID <= 0 || CompanyID == LoginCompanyID)
            {
                IList<Users> own = ClusterOwnUsers(new Users().IUsers<Users>(LoginCompanyID, LoginEquipmentType), LoginCompanyID);
                return Json(new { data = own.Where(u => u.UserID > 0).Select(u => new { id = u.UserID, text = u.UserName }) }, JsonRequestBehavior.AllowGet);
            }
            var rows = new WorkflowEngine().ICompanyUsers(LoginEquipmentType, LoginCompanyID, CompanyID);
            return Json(new { data = rows.Select(u => new { id = u.UserID, text = u.UserName }) }, JsonRequestBehavior.AllowGet);
        }

        [HttpGet]
        public JsonResult EmployeeList()
        {
            var rows = new WorkflowEngine().IEmployees(LoginEquipmentType, LoginCompanyID);
            return Json(new { data = rows.Select(e => new { id = e.EmployeeID, text = e.EmployeeName + " (" + e.EmployeeID + ")", hasUser = e.HasUser }) }, JsonRequestBehavior.AllowGet);
        }

        [HttpGet]
        public JsonResult ReturnTargets(int InstanceID, int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            var rows = new WorkflowEngine().ReturnTargets(LoginEquipmentType, CompanyID, InstanceID);
            return Json(new { data = rows.Where(u => u.UserID != LoginUserID).Select(u => new { id = u.UserID, text = u.UserName }) }, JsonRequestBehavior.AllowGet);
        }

        [HttpGet]
        public JsonResult GetStatusMap(int FormID, string MenuUrl = null)
        {
            WorkflowEngine eng = new WorkflowEngine();
            WorkflowStatusMapRow m = eng.StatusMap(LoginEquipmentType, LoginCompanyID, FormID);
            WorkflowFormRouteRow rt = eng.FormRoute(LoginEquipmentType, LoginCompanyID, FormID);
            IList<WorkflowColumnRow> cols = string.IsNullOrWhiteSpace(m.TableName) ? new List<WorkflowColumnRow>() : eng.TableColumns(LoginEquipmentType, LoginCompanyID, m.TableName);
            WorkflowStatusMapRow guess = null;
            if (string.IsNullOrWhiteSpace(m.TableName))
            {
                // no status map yet: offer the screen's own table (from its controller) so its fields can be picked
                string[] mr = MenuRoute(MenuUrl);
                string ctl = mr != null ? mr[0] : rt.Controller;
                try { guess = eng.GuessTable(LoginEquipmentType, LoginCompanyID, ctl, out cols); } catch (Exception) { guess = null; cols = new List<WorkflowColumnRow>(); }
            }
            return Json(new { map = m, guess = guess, columns = cols.Select(c => c.ColumnName), route = rt }, JsonRequestBehavior.AllowGet);
        }

        // the description template uses document fields but the screen has no table mapping: map its own table (key only, no status updates)
        private void AutoMapForTemplate(WorkflowEngine eng, int FormID, string Controller, string Template)
        {
            string[] builtin = { "Action", "DocumentID", "StepName", "FromUser", "Note" };
            bool usesCols = System.Text.RegularExpressions.Regex.Matches(Template ?? "", @"\{([A-Za-z0-9_]+)\}").Cast<System.Text.RegularExpressions.Match>()
                .Any(x => !builtin.Contains(x.Groups[1].Value, StringComparer.OrdinalIgnoreCase));
            if (!usesCols) { return; }
            if (!string.IsNullOrWhiteSpace(eng.StatusMap(LoginEquipmentType, LoginCompanyID, FormID).TableName)) { return; }
            string ctl = string.IsNullOrWhiteSpace(Controller) ? eng.FormRoute(LoginEquipmentType, LoginCompanyID, FormID).Controller : Controller;
            IList<WorkflowColumnRow> cols;
            WorkflowStatusMapRow g = eng.GuessTable(LoginEquipmentType, LoginCompanyID, ctl, out cols);
            if (g == null) { return; }
            eng.SaveStatusMap(LoginEquipmentType, LoginCompanyID, FormID, g.TableName, g.KeyColumn, "", null, null, null, null, null);
            WorkflowGuardCache.Invalidate(LoginCompanyID);
        }

        [HttpPost]
        public JsonResult SaveFormPage(int FormID, string MenuUrl, string DocActions, string IdParam, string GuardActions)
        {
            WorkflowEngine eng = new WorkflowEngine();
            string[] route = MenuRoute(MenuUrl);
            string ctl = route != null ? route[0] : eng.FormRoute(LoginEquipmentType, LoginCompanyID, FormID).Controller;
            if (string.IsNullOrWhiteSpace(ctl)) { return Json(new { success = 0 }); }
            string idp = (IdParam ?? "").Trim();
            if (idp.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_')) { idp = ""; }
            int r = eng.SaveFormPage(LoginEquipmentType, LoginCompanyID, FormID, ctl, route != null ? route[1] : null, CleanList(DocActions), idp.Length > 0 ? idp : null, CleanList(GuardActions));
            return Json(new { success = r > 0 ? 1 : 0 });
        }

        [HttpGet]
        public JsonResult GetTableColumns(string TableName)
        {
            if (string.IsNullOrWhiteSpace(TableName) || TableName.Any(ch => !char.IsLetterOrDigit(ch) && ch != '_' && ch != '.')) { return Json(new { columns = new string[0] }, JsonRequestBehavior.AllowGet); }
            var cols = new WorkflowEngine().TableColumns(LoginEquipmentType, LoginCompanyID, TableName.Trim());
            return Json(new { columns = cols.Select(c => c.ColumnName) }, JsonRequestBehavior.AllowGet);
        }

        private static int? ToNInt(string s)
        {
            int v;
            return int.TryParse((s ?? "").Trim(), out v) ? (int?)v : null;
        }

        [HttpPost]
        public JsonResult SaveStatusMap(int FormID, string TableName, string KeyColumn, string StatusColumn, string SubmitStatus, string ApprovedStatus, string RejectedStatus, string ReturnedStatus, string ReferredStatus)
        {
            Func<string, bool> ok = s => string.IsNullOrWhiteSpace(s) || s.All(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '.');
            if (!ok(TableName) || !ok(KeyColumn) || !ok(StatusColumn)) { return Json(new { success = 0 }); }
            int r = new WorkflowEngine().SaveStatusMap(LoginEquipmentType, LoginCompanyID, FormID, (TableName ?? "").Trim(), (KeyColumn ?? "").Trim(), (StatusColumn ?? "").Trim(),
                ToNInt(SubmitStatus), ToNInt(ApprovedStatus), ToNInt(RejectedStatus), ToNInt(ReturnedStatus), ToNInt(ReferredStatus));
            WorkflowGuardCache.Invalidate(LoginCompanyID);
            return Json(new { success = r > 0 ? 1 : 0, result = r });
        }

        private static string CleanList(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) { return null; }
            var parts = s.Split(',').Select(a => a.Trim()).Where(a => a.Length > 0 && a.Length <= 100 && a.All(ch => char.IsLetterOrDigit(ch) || ch == '_' || ch == '.')).Distinct().ToList();
            return parts.Count > 0 ? string.Join(",", parts) : null;
        }

        private static readonly string[] AllowedExt = { ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".webp", ".pdf", ".doc", ".docx", ".xls", ".xlsx", ".ppt", ".pptx", ".txt", ".zip" };
        private const int MaxBytes = 20 * 1024 * 1024;

        private string AttachFolder(int CompanyID, int FormID, int DocumentID)
        {
            return Server.MapPath("~/Image/Workflow/" + CompanyID + "/" + FormID + "/" + DocumentID);
        }

        [HttpPost]
        public JsonResult SaveStepValues(int InstanceID, string ValuesJson, int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            WorkflowEngine eng = new WorkflowEngine();
            WorkflowStepRightsRow r = eng.StepRights(LoginEquipmentType, CompanyID, LoginUserID, InstanceID);
            if (r.StatusID != 1 || r.IsAssignee != 1) { return Json(new { success = 0 }); }
            var defs = WorkflowEngine.ParseStepFields(r.StepFields);
            Dictionary<string, object> vals;
            try { vals = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(ValuesJson ?? "{}") ?? new Dictionary<string, object>(); }
            catch { vals = new Dictionary<string, object>(); }
            foreach (var d in defs.Where(x => !string.IsNullOrWhiteSpace(x.name)))
            {
                object v;
                if (!vals.TryGetValue(d.name, out v)) { continue; }
                string s = v == null ? null : Convert.ToString(v);
                if (s != null && s.Length > 4000) { s = s.Substring(0, 4000); }
                eng.SaveStepValue(LoginEquipmentType, CompanyID, InstanceID, r.CurrentStepOrder, d.name, s, LoginUserID);
            }
            return Json(new { success = 1 });
        }

        [HttpPost]
        public JsonResult AttachUpload(int InstanceID, int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            WorkflowEngine eng = new WorkflowEngine();
            WorkflowStepRightsRow r = eng.StepRights(LoginEquipmentType, CompanyID, LoginUserID, InstanceID);
            if (r.StatusID != 1 || r.IsAssignee != 1) { return Json(new { success = 0 }); }
            int saved = 0;
            var rejected = new List<string>();
            string folder = AttachFolder(CompanyID, r.FormID, r.DocumentID);
            for (int i = 0; i < Request.Files.Count; i++)
            {
                HttpPostedFileBase f = Request.Files[i];
                if (f == null || f.ContentLength == 0) { continue; }
                string original = Path.GetFileName(f.FileName);
                string ext = (Path.GetExtension(original) ?? "").ToLowerInvariant();
                if (!AllowedExt.Contains(ext) || f.ContentLength > MaxBytes) { rejected.Add(original); continue; }
                if (!Directory.Exists(folder)) { Directory.CreateDirectory(folder); }
                string stored = Guid.NewGuid().ToString("N") + ext;
                f.SaveAs(Path.Combine(folder, stored));
                if (eng.SaveAttachment(LoginEquipmentType, CompanyID, InstanceID, r.CurrentStepOrder, original, stored, ext, f.ContentLength, LoginUserID) > 0) { saved++; }
            }
            return Json(new { success = saved > 0 ? 1 : 0, saved = saved, rejected = rejected });
        }

        [HttpPost]
        public JsonResult AttachDelete(int id, int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            WorkflowEngine eng = new WorkflowEngine();
            var a = eng.IAttachments(LoginEquipmentType, CompanyID, 0, 0, id).FirstOrDefault();
            if (a == null) { return Json(new { success = 0 }); }
            WorkflowStepRightsRow r = eng.StepRights(LoginEquipmentType, CompanyID, LoginUserID, a.InstanceID);
            if (r.StatusID != 1 || r.CurrentStepOrder != a.StepOrder || a.CreatedUser != LoginUserID) { return Json(new { success = 0 }); }
            return Json(new { success = eng.DeleteAttachment(LoginEquipmentType, CompanyID, id, LoginUserID) > 0 ? 1 : 0 });
        }

        [HttpGet]
        public ActionResult AttachDownload(int id, int LoginCompanyID = 0, int inline = 0)
        {
            if (Session["UserProfile"] == null) { return HttpNotFound(); }
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            var a = new WorkflowEngine().IAttachments(LoginEquipmentType, CompanyID, 0, 0, id).FirstOrDefault();
            if (a == null || a.CompanyID != CompanyID) { return HttpNotFound(); }
            string path = Path.Combine(AttachFolder(a.CompanyID, a.FormID, a.DocumentID), a.StoredName ?? "");
            if (!System.IO.File.Exists(path)) { return HttpNotFound(); }
            string mime = MimeMapping.GetMimeMapping(a.AttachName ?? a.StoredName);
            if (inline == 1)
            {
                Response.AppendHeader("Content-Disposition", "inline; filename=\"" + Uri.EscapeDataString(a.AttachName ?? a.StoredName) + "\"");
                return File(path, mime);
            }
            return File(path, mime, a.AttachName ?? a.StoredName);
        }

        private static readonly HashSet<string> IdSkip = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "LoginCompanyID", "CompanyID", "EquipmentTypeID", "EquipTypeID", "LoginEquipmentType", "UserID", "FormID",
            "SiteID", "DepartmentID", "BuildingID", "FloorID", "RoomID", "ISEndUser", "OnlyView", "TypeID", "StatusID", "LangID", "FormTypeID", "wfInst"
        };

        private int DocFromUrl(string u, string template, string idKey, out string controller)
        {
            controller = null;
            if (string.IsNullOrWhiteSpace(u) || !Url.IsLocalUrl(u.Trim())) { return 0; }
            string[] route = MenuRoute(u);
            if (route == null) { return 0; }
            controller = route[0];
            string path = u.Trim().Split('?', '#')[0];
            string root = Url.Content("~/");
            if (root.Length > 1 && path.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { path = "/" + path.Substring(root.Length); }
            string[] parts = path.Trim('/').Split('/');
            int id;
            if (parts.Length > 2 && int.TryParse(parts[2], out id) && id > 0) { return id; }
            int q = u.IndexOf('?');
            if (q < 0) { return 0; }
            var qs = HttpUtility.ParseQueryString(u.Substring(q + 1).Split('#')[0]);
            if (int.TryParse(qs["id"], out id) && id > 0) { return id; }
            if (!string.IsNullOrWhiteSpace(idKey) && int.TryParse(qs[idKey.Trim()], out id) && id > 0) { return id; }
            var fixedKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int tq = (template ?? "").IndexOf('?');
            if (tq >= 0)
            {   
                var tqs = HttpUtility.ParseQueryString(template.Substring(tq + 1).Split('#')[0]);
                foreach (string k in tqs.AllKeys) { if (!string.IsNullOrEmpty(k)) { fixedKeys.Add(k); } }
            }
            foreach (string k in qs.AllKeys)
            {
                if (string.IsNullOrEmpty(k) || IdSkip.Contains(k) || fixedKeys.Contains(k) || !(k.EndsWith("ID", StringComparison.OrdinalIgnoreCase) || k.EndsWith("No", StringComparison.OrdinalIgnoreCase))) { continue; }
                if (int.TryParse(qs[k], out id) && id > 0) { return id; }
            }
            return 0;
        }

        private string TaskIdKey(WorkflowEngine eng, int CompanyID, WorkflowStepRightsRow r)
        {
            if (!string.IsNullOrWhiteSpace(r.TargetIdParam)) { return r.TargetIdParam.Trim(); }
            return r.TargetFormID > 0 ? eng.FormRoute(LoginEquipmentType, CompanyID, r.TargetFormID).IdParam : null;
        }

        private object Prefill(WorkflowEngine eng, int CompanyID, WorkflowStepRightsRow r)
        {
            var items = WorkflowEngine.ParsePrefill(r.PrefillMap).Where(p => !string.IsNullOrWhiteSpace(p.target) && !string.IsNullOrWhiteSpace(p.source)).ToList();
            if (items.Count == 0) { return new object[0]; }
            var vals = eng.SourceValues(LoginEquipmentType, CompanyID, r.FormID, r.DocumentID, string.Join(",", items.Select(p => p.source.Trim()).Distinct()));
            return items.Select(p => new
            {
                target = p.target.Trim(),
                value = string.Equals(p.source.Trim(), "DocumentID", StringComparison.OrdinalIgnoreCase)
                    ? r.DocumentID.ToString()
                    : (vals.FirstOrDefault(v => string.Equals(v.ColumnName, p.source.Trim(), StringComparison.OrdinalIgnoreCase)) ?? new WorkflowSourceValueRow()).ColumnValue ?? ""
            }).ToList();
        }

        [HttpGet]
        public JsonResult TaskInfo(int InstanceID, int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            WorkflowEngine eng = new WorkflowEngine();
            WorkflowStepRightsRow r = eng.StepRights(LoginEquipmentType, CompanyID, LoginUserID, InstanceID);
            if (r.StatusID != 1 || r.IsAssignee != 1 || (r.StepType != 2 && MenuRoute(r.TargetUrl) == null)) { return Json(new { valid = false }, JsonRequestBehavior.AllowGet); }
            var info = eng.IStatus(LoginEquipmentType, CompanyID, r.FormID, r.DocumentID, LoginUserID).FirstOrDefault();
            string[] route = MenuRoute(r.TargetUrl);
            return Json(new
            {
                valid = true,
                instanceID = r.InstanceID,
                stepName = info == null ? "" : info.CurrentStepName,
                targetName = r.TargetName ?? "",
                targetController = route == null ? "" : route[0],
                idKey = TaskIdKey(eng, CompanyID, r) ?? "",
                requireLink = r.RequireLink == 1,
                isApproval = r.StepType != 2,
                canReturn = r.CanReturn == 1,
                documentID = r.DocumentID,
                sourceUrl = Url.Action("Open", "Workflow", new { FormID = r.FormID, DocumentID = r.DocumentID, LoginCompanyID = CompanyID, View = 1 }),
                fields = WorkflowEngine.ParseStepFields(r.StepFields),
                values = eng.IStepValues(LoginEquipmentType, CompanyID, r.InstanceID).Where(v => v.StepOrder == r.CurrentStepOrder),
                requireAttachment = r.RequireAttachment == 1,
                attachCount = eng.IAttachments(LoginEquipmentType, CompanyID, r.FormID, r.DocumentID).Count(a => a.InstanceID == r.InstanceID && a.StepOrder == r.CurrentStepOrder),
                prefill = Prefill(eng, CompanyID, r)
            }, JsonRequestBehavior.AllowGet);
        }

        [HttpPost]
        public JsonResult CompleteTask(int InstanceID, string PageUrl, string Note, int LoginCompanyID = 0, int Decision = 1, int PageDocID = 0, string OpenUrl = null)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            WorkflowEngine eng = new WorkflowEngine();
            WorkflowStepRightsRow r = eng.StepRights(LoginEquipmentType, CompanyID, LoginUserID, InstanceID);
            if (r.StatusID != 1 || r.IsAssignee != 1 || (r.StepType != 2 && MenuRoute(r.TargetUrl) == null)) { return Json(new { success = 0, result = -2 }); }
            if (Decision != 1 && Decision != 2 && Decision != 3) { Decision = 1; }
            if (r.StepType == 2) { Decision = 1; }
            string ctl;
            string idKey = TaskIdKey(eng, CompanyID, r);
            int doc = DocFromUrl(PageUrl, r.TargetUrl, idKey, out ctl);
            if (PageDocID > 0 && ctl != null) { doc = PageDocID; }
            if (doc <= 0 && !string.IsNullOrWhiteSpace(OpenUrl) && !string.IsNullOrWhiteSpace(idKey))
            {
                string[] oroute = MenuRoute(OpenUrl);
                int oq = OpenUrl.IndexOf('?');
                int od;
                if (oroute != null && oq >= 0 && ctl != null && string.Equals(oroute[0], ctl, StringComparison.OrdinalIgnoreCase)
                    && int.TryParse(HttpUtility.ParseQueryString(OpenUrl.Substring(oq + 1).Split('#')[0])[idKey.Trim()], out od) && od > 0) { doc = od; }
            }
            string[] target = MenuRoute(r.TargetUrl);
            if (doc > 0 && target != null && string.Equals(ctl, target[0], StringComparison.OrdinalIgnoreCase))
            {
                eng.SaveLink(LoginEquipmentType, CompanyID, InstanceID, r.CurrentStepOrder, r.TargetFormID, doc, PageUrl.Length > 1000 ? PageUrl.Substring(0, 1000) : PageUrl, LoginUserID);
            }
            int result = eng.Act(LoginEquipmentType, CompanyID, InstanceID, Decision, Note, LoginUserID, LoginUserName);
            return Json(new { success = result >= 0 ? 1 : 0, result = result, missing = eng.LastMissing ?? new List<string>() });
        }

        [HttpGet]
        public JsonResult Status(int FormID, int DocumentID, int LoginCompanyID = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            WorkflowEngine eng = new WorkflowEngine();
            IList<WorkflowInstanceInfo> inst = eng.IStatus(LoginEquipmentType, CompanyID, FormID, DocumentID, LoginUserID);
            if (inst.Count > 0 && inst[0].StatusID == 1 && inst[0].StepMode == 3 && inst[0].CanView)
            {
                eng.Act(LoginEquipmentType, CompanyID, inst[0].InstanceID, 4, null, LoginUserID, LoginUserName);
                inst = eng.IStatus(LoginEquipmentType, CompanyID, FormID, DocumentID, LoginUserID);
            }
            IList<WorkflowActionRow> hist = eng.IHistory(LoginEquipmentType, CompanyID, FormID, DocumentID);
            bool pending = inst.Count > 0 && inst[0].StatusID == 1;
            WorkflowStepRightsRow rights = eng.StepRights(LoginEquipmentType, CompanyID, LoginUserID, 0, FormID, DocumentID);
            int instID = inst.Count > 0 ? inst[0].InstanceID : 0;
            return Json(new
            {
                instance = inst.Count > 0 ? inst[0] : null,
                canApprove = pending && inst[0].CanApprove,
                canComment = pending && inst[0].CanComment,
                rights = rights,
                stepFields = WorkflowEngine.ParseStepFields(rights.StepFields),
                stepValues = instID > 0 ? eng.IStepValues(LoginEquipmentType, CompanyID, instID) : new List<WorkflowStepValueRow>(),
                attachments = eng.IAttachments(LoginEquipmentType, CompanyID, FormID, DocumentID),
                links = instID > 0 ? eng.ILinks(LoginEquipmentType, CompanyID, instID) : new List<WorkflowLinkRow>(),
                progress = eng.IProgress(LoginEquipmentType, CompanyID, instID),
                taskUrl = pending && rights.IsAssignee == 1 && (rights.StepType == 2 || MenuRoute(rights.TargetUrl) != null) ? Url.Action("Open", "Workflow", new { FormID = FormID, DocumentID = DocumentID, LoginCompanyID = CompanyID }) : "",
                printAllowed = eng.PrintAllowed(LoginEquipmentType, CompanyID, FormID, null, DocumentID, ISEndUser, LoginUserID),
                gatedActions = eng.FormSetting(LoginEquipmentType, CompanyID, FormID).GatedActions ?? "",
                history = hist
            }, JsonRequestBehavior.AllowGet);
        }

        private string[] MenuRoute(string u)
        {
            if (string.IsNullOrWhiteSpace(u) || !Url.IsLocalUrl(u.Trim())) { return null; }
            string path = u.Trim().Split('?', '#')[0];
            string root = Url.Content("~/");
            if (root.Length > 1 && path.StartsWith(root, System.StringComparison.OrdinalIgnoreCase)) { path = "/" + path.Substring(root.Length); }
            string[] parts = path.Trim('/').Split('/');
            if (parts.Length == 0 || parts[0].Length == 0 || parts[0].Length > 200) { return null; }
            foreach (char ch in parts[0]) { if (!char.IsLetterOrDigit(ch) && ch != '_') { return null; } }
            if (string.Equals(parts[0], "Workflow", System.StringComparison.OrdinalIgnoreCase)) { return null; }
            return new[] { parts[0], parts.Length > 1 ? parts[1] : "Index" };
        }

        private string SafeDocUrl(string u)
        {
            if (string.IsNullOrWhiteSpace(u)) { return null; }
            u = u.Trim();
            if (u.Length > 1000 || !Url.IsLocalUrl(u) || u.IndexOf("/Workflow/", System.StringComparison.OrdinalIgnoreCase) >= 0) { return null; }
            return u;
        }

        private bool WaitsForMe(WorkflowEngine eng, int CompanyID, int FormID, int DocumentID)
        {
            WorkflowStepRightsRow r = eng.StepRights(LoginEquipmentType, CompanyID, LoginUserID, 0, FormID, DocumentID);
            return r.IsReturnedToMe == 1 || (r.StatusID == 1 && (r.IsAssignee == 1 || r.IsReferee == 1));
        }

        // The saved address was taken from the submitter's page, where the company is the login company and is
        // not written in it. For a user of another company (cluster approver) it has to be written, otherwise
        // the page opens on the cluster itself and the approval panel does not appear.
        private string SiteDocUrl(string url, int CompanyID)
        {
            if (CompanyID <= 0 || CompanyID == this.LoginCompanyID) { return url; }
            int h = url.IndexOf('#');
            string hash = h >= 0 ? url.Substring(h) : "";
            if (h >= 0) { url = url.Substring(0, h); }
            foreach (string key in new[] { "LoginCompanyID", "CompanyID" })
            {
                var rx = new System.Text.RegularExpressions.Regex("([?&]" + key + "=)[^&]*", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                if (rx.IsMatch(url)) { url = rx.Replace(url, "${1}" + CompanyID); }
                else { url += (url.Contains("?") ? "&" : "?") + key + "=" + CompanyID; }
            }
            return url + hash;
        }

        public ActionResult Open(int FormID = 0, int DocumentID = 0, int LoginCompanyID = 0, int View = 0)
        {
            int CompanyID = LoginCompanyID == 0 ? this.LoginCompanyID : LoginCompanyID;
            if (DocumentID > 0 && FormID > 0)
            {
                WorkflowEngine chk = new WorkflowEngine();
                // the cluster may have a document with the same number as the site's (screens always do):
                // open the one that is waiting for this user
                if (CompanyID == this.LoginCompanyID && !WaitsForMe(chk, CompanyID, FormID, DocumentID))
                {
                    int mine = chk.ClusterDocCompany(LoginEquipmentType, CompanyID, FormID, DocumentID, LoginUserID);
                    if (mine > 0 && WaitsForMe(chk, mine, FormID, DocumentID)) { CompanyID = mine; }
                }
                if (chk.DocStatus(LoginEquipmentType, CompanyID, FormID, DocumentID) == 0)
                {
                    int site = chk.ClusterDocCompany(LoginEquipmentType, CompanyID == this.LoginCompanyID ? CompanyID : this.LoginCompanyID, FormID, DocumentID, LoginUserID);
                    if (site > 0) { CompanyID = site; }
                }
                if (chk.DocStatus(LoginEquipmentType, CompanyID, FormID, DocumentID) == 0 && chk.DocStatus(LoginEquipmentType, CompanyID, FormID, DocumentID, 0) > 0)
                {
                    bool ar = System.Threading.Thread.CurrentThread.CurrentUICulture.TwoLetterISOLanguageName == "ar";
                    string msg = HttpUtility.HtmlEncode(OMWeb.Content.Texts.Maintenance2.WfOtherLoginType);
                    return Content("<!DOCTYPE html><html dir=\"" + (ar ? "rtl" : "ltr") + "\"><head><meta charset=\"utf-8\"><title>" + msg + "</title></head>"
                        + "<body style=\"font-family:Tahoma,Arial,sans-serif;display:flex;align-items:center;justify-content:center;height:90vh;margin:0\">"
                        + "<div style=\"border:1px solid #f0ad4e;background:#fff8e6;color:#8a5a00;padding:24px 32px;border-radius:6px;font-size:18px;text-align:center\">" + msg
                        + "<div style=\"margin-top:16px\"><a href=\"" + Url.Action("Index", "Home") + "\">" + HttpUtility.HtmlEncode(OMWeb.Content.Texts.Maintenance2.WfBackHome) + "</a></div></div></body></html>", "text/html", System.Text.Encoding.UTF8);
                }
            }
            if (View == 0 && DocumentID > 0 && FormID > 0)
            {
                WorkflowStepRightsRow tr = new WorkflowEngine().StepRights(LoginEquipmentType, CompanyID, LoginUserID, 0, FormID, DocumentID);
                if (tr.StatusID == 1 && tr.IsAssignee == 1 && MenuRoute(tr.TargetUrl) != null)
                {
                    string t = new WorkflowEngine().ResolveUrl(LoginEquipmentType, CompanyID, FormID, DocumentID, tr.TargetUrl.Trim(), tr.InstanceID);
                    if (t.IndexOf("LoginCompanyID=", StringComparison.OrdinalIgnoreCase) < 0) { t += (t.Contains("?") ? "&" : "?") + "LoginCompanyID=" + CompanyID; }
                    return Redirect(Url.Content("~/" + t.TrimStart('~', '/')) + "&wfInst=" + tr.InstanceID);
                }
            }
            if (DocumentID > 0 && FormID > 0)
            {
                string saved = SafeDocUrl(new WorkflowEngine().DocUrl(LoginEquipmentType, CompanyID, FormID, DocumentID));
                if (saved != null) { return Redirect(SiteDocUrl(saved, CompanyID)); }
            }
            if (DocumentID > 0 && FormID > 0)
            {
                string url = new WorkflowEngine().FormUrl(LoginEquipmentType, CompanyID, FormID);
                if (!string.IsNullOrWhiteSpace(url))
                {
                    int uq = url.IndexOf('?');
                    string extra = uq >= 0 ? url.Substring(uq + 1).Split('#')[0].Trim('&') : "";
                    string[] parts = (uq >= 0 ? url.Substring(0, uq) : url).Trim().TrimStart('~').Trim('/').Split('/');
                    if (parts.Length > 0 && parts[0].Length > 0)
                        return Redirect(Url.Content("~/" + parts[0] + "/CreateOrEdit/" + DocumentID + "?LoginCompanyID=" + CompanyID + (extra.Length > 0 ? "&" + extra : "")));
                }
            }
            return RedirectToAction("Index", "Home");
        }
    }
}
