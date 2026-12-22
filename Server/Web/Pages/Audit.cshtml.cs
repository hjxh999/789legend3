using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using Server.Web.Services;
using System.Collections.Generic;

namespace Server.Web.Pages
{
    [Authorize]
    public class AuditModel : PageModel
    {
        private readonly AuditService _audit;

        public AuditModel(AuditService audit)
        {
            _audit = audit;
        }

        public List<AuditRecord> Records { get; set; } = new();

        [BindProperty(SupportsGet = true)]
        public string? Keyword { get; set; }

        [BindProperty(SupportsGet = true)]
        public int Take { get; set; } = 200;

        /// <summary>本次扫描过的日志行数（用于提示日志规模）</summary>
        public int ScannedLines { get; set; }

        public string LogPath => _audit.FilePath;

        public string FileSizeText
        {
            get
            {
                var size = _audit.FileSize();
                if (size >= 1024 * 1024) return $"{size / 1024.0 / 1024.0:F1} MB";
                if (size >= 1024) return $"{size / 1024.0:F1} KB";
                return $"{size} B";
            }
        }

        public void OnGet()
        {
            if (Take <= 0 || Take > 2000) Take = 200;

            Records = _audit.ReadRecent(Take, Keyword, out var scanned);
            ScannedLines = scanned;
        }
    }
}
