using System.Collections.Generic;
using System.Linq;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Envir;

namespace Server.Web.Pages
{
    [Authorize]
    public class EventsModel : PageModel
    {
        public List<EventManager.EventView> Events { get; set; } = new();

        public bool IsAjaxRequest =>
            Request.Headers["X-Requested-With"].FirstOrDefault() == "XMLHttpRequest";

        public void OnGet()
        {
            Events = EventManager.GetAll();
        }

        public IActionResult OnPostToggle([FromForm] string kind, [FromForm] bool enabled)
        {
            var by = User?.Identity?.Name ?? "后台";
            var (ok, msg) = EventManager.Immediate(kind, enabled, by);
            Events = EventManager.GetAll();
            return IsAjaxRequest
                ? new JsonResult(new { success = ok, message = msg, events = Events })
                : Page();
        }

        public IActionResult OnPostSchedule([FromForm] string kind, [FromForm] string start, [FromForm] string end)
        {
            var by = User?.Identity?.Name ?? "后台";
            var (ok, msg) = EventManager.Schedule(kind, start, end, by);
            Events = EventManager.GetAll();
            return IsAjaxRequest
                ? new JsonResult(new { success = ok, message = msg, events = Events })
                : Page();
        }
    }
}
