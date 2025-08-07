    using Microsoft.AspNetCore.Mvc;
    using Microsoft.AspNetCore.Authorization;
    using Microsoft.EntityFrameworkCore;
    using OnlineAssessment.Web.Models;
    using System.Security.Claims;
    using Docnet.Core;
    using Docnet.Core.Models;
    using SixLabors.ImageSharp;
    using SixLabors.ImageSharp.PixelFormats;
    using SixLabors.ImageSharp.Drawing.Processing;
    using SixLabors.ImageSharp.Processing;
    using SixLabors.Fonts;
    using QuestPDF.Fluent;
    using QuestPDF.Helpers;
    using QuestPDF.Infrastructure;

    namespace OnlineAssessment.Web.Controllers
    {
        [Authorize]
        public class UserProfileController : Controller
        {
            private readonly AppDbContext _context;
            private readonly ILogger<UserProfileController> _logger;
            private readonly IWebHostEnvironment _env;

            public UserProfileController(AppDbContext context, ILogger<UserProfileController> logger, IWebHostEnvironment env)
            {
                _context = context;
                _logger = logger;
                _env = env;
            }

            [HttpGet]
            [Route("UserProfile")]
            [Route("UserProfile/Index")]
            public async Task<IActionResult> Index()
            {
                try
                {
                    var userSapId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                    var userRole = User.FindFirst(ClaimTypes.Role)?.Value;
                    var userName = User.Identity?.Name;
                    var userEmail = User.FindFirst(ClaimTypes.Email)?.Value;

                    _logger.LogInformation($"UserProfile Index - CALLED! User: {userName}, SapId: {userSapId}, Role: {userRole}, Email: {userEmail}");

                    // If SapId is missing but we have email, try to find the user by email
                    if (string.IsNullOrEmpty(userSapId) && !string.IsNullOrEmpty(userEmail) && !string.IsNullOrEmpty(userRole))
                    {
                        _logger.LogWarning($"SapId claim is missing. Attempting to find user by email: {userEmail}");

                        try
                        {
                            if (userRole == "Candidate")
                            {
                                var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == userEmail.ToLower());
                                if (user != null)
                                {
                                    userSapId = user.SapId;
                                    _logger.LogInformation($"Found user by email. SapId: {userSapId}");
                                }
                            }
                            else if (userRole == "Organization")
                            {
                                var org = await _context.Organizations.FirstOrDefaultAsync(o => o.Email.ToLower() == userEmail.ToLower());
                                if (org != null)
                                {
                                    userSapId = org.SapId;
                                    _logger.LogInformation($"Found organization by email. SapId: {userSapId}");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "Error finding user by email");
                        }
                    }

                    if (string.IsNullOrEmpty(userSapId) || string.IsNullOrEmpty(userRole))
                    {
                        _logger.LogWarning("User not authenticated or missing claims. Redirecting to login.");
                        return RedirectToAction("Login", "Auth");
                    }

                    // Handle differently based on role
                    if (userRole == "Candidate")
                    {
                        var user = await _context.Users.FindAsync(userSapId);
                        if (user == null)
                        {
                            return NotFound();
                        }

                        // Removed canDownloadLoi logic: LOI is available for everyone
                        return View(user);
                    }
                    else if (userRole == "SpecialUser")
                    {
                        var specialUser = await _context.SpecialUsers.FindAsync(userSapId);
                        if (specialUser == null)
                        {
                            return NotFound();
                        }

                        return View("SpecialUserProfile", specialUser);
                    }
                    else if (userRole == "Organization")
                    {
                        // Organizations should use their own profile page, not the user profile page
                        return RedirectToAction("TokenManagement", "Organization");
                    }

                    return RedirectToAction("Login", "Auth");
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error retrieving user profile");
                    return RedirectToAction("Index", "Home");
                }
            }

            [HttpGet]
            public async Task<IActionResult> GetUserInfo()
            {
                try
                {
                    var userSapId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                    var userRole = User.FindFirst(ClaimTypes.Role)?.Value;
                    var userName = User.Identity?.Name;
                    var userEmail = User.FindFirst(ClaimTypes.Email)?.Value;

                    _logger.LogInformation($"GetUserInfo - User: {userName}, SapId: {userSapId}, Role: {userRole}, Email: {userEmail}, IsAuthenticated: {User.Identity?.IsAuthenticated}");

                    // If SapId is missing but we have email, try to find the user by email
                    if (string.IsNullOrEmpty(userSapId) && !string.IsNullOrEmpty(userEmail) && !string.IsNullOrEmpty(userRole))
                    {
                        _logger.LogWarning($"GetUserInfo - SapId claim is missing. Attempting to find user by email: {userEmail}");

                        try
                        {
                            if (userRole == "Candidate")
                            {
                                var user = await _context.Users.FirstOrDefaultAsync(u => u.Email.ToLower() == userEmail.ToLower());
                                if (user != null)
                                {
                                    userSapId = user.SapId;
                                    _logger.LogInformation($"GetUserInfo - Found user by email. SapId: {userSapId}");
                                }
                            }
                            else if (userRole == "SpecialUser")
                            {
                                var specialUser = await _context.SpecialUsers.FirstOrDefaultAsync(s => s.Email.ToLower() == userEmail.ToLower());
                                if (specialUser != null)
                                {
                                    userSapId = specialUser.UsersSapId;
                                    _logger.LogInformation($"GetUserInfo - Found special user by email. SapId: {userSapId}");
                                }
                            }
                            else if (userRole == "Organization")
                            {
                                var org = await _context.Organizations.FirstOrDefaultAsync(o => o.Email.ToLower() == userEmail.ToLower());
                                if (org != null)
                                {
                                    userSapId = org.SapId;
                                    _logger.LogInformation($"GetUserInfo - Found organization by email. SapId: {userSapId}");
                                }
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogError(ex, "GetUserInfo - Error finding user by email");
                        }
                    }

                    if (string.IsNullOrEmpty(userSapId) || string.IsNullOrEmpty(userRole))
                    {
                        _logger.LogWarning("GetUserInfo - User not authenticated or missing claims");
                        return Json(new { success = false, message = "User not authenticated" });
                    }

                    // Handle differently based on role
                    if (userRole == "Candidate")
                    {
                        var user = await _context.Users.FindAsync(userSapId);
                        if (user == null)
                        {
                            return Json(new { success = false, message = "User not found" });
                        }

                        // For candidate users, include candidate-specific fields
                        return Json(new
                        {
                            success = true,
                            user = new
                            {
                                username = user.Username,
                                email = user.Email,
                                firstName = user.FirstName,
                                lastName = user.LastName,
                                photoUrl = user.PhotoUrl,
                                role = user.Role.ToString(),
                                keySkills = user.KeySkills,
                                employment = user.Employment,
                                education = user.Education,
                                category = user.Category
                            }
                        });
                    }
                    else if (userRole == "SpecialUser")
                    {
                        var specialUser = await _context.SpecialUsers.FindAsync(userSapId);
                        if (specialUser == null)
                        {
                            return Json(new { success = false, message = "Special user not found" });
                        }

                        // For special users, return special user data
                        return Json(new
                        {
                            success = true,
                            user = new
                            {
                                username = specialUser.Username,
                                email = specialUser.Email,
                                fullName = specialUser.FullName,
                                role = "SpecialUser",
                                category = specialUser.Category,
                                education = specialUser.Education,
                                employment = specialUser.Employment,
                                mobileNumber = specialUser.MobileNumber,
                                description = specialUser.Description,
                                isActive = specialUser.IsActive
                            }
                        });
                    }
                    else if (userRole == "Organization")
                    {
                        var organization = await _context.Organizations.FindAsync(userSapId);
                        if (organization == null)
                        {
                            return Json(new { success = false, message = "Organization not found" });
                        }

                        // For organizations, return organization data
                        return Json(new
                        {
                            success = true,
                            user = new
                            {
                                username = organization.Username,
                                email = organization.Email,
                                role = "Organization"
                            },
                            organization = new
                            {
                                name = organization.Name,
                                contactPerson = organization.ContactPerson,
                                email = organization.Email,
                                phoneNumber = organization.PhoneNumber,
                                address = organization.Address,
                                website = organization.Website,
                                description = organization.Description,
                                logoUrl = organization.LogoUrl
                            }
                        });
                    }

                    // Fallback response
                    return Json(new { success = false, message = "Invalid user role" });
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error retrieving user info");
                    return Json(new { success = false, message = "An error occurred" });
                }
            }

            [HttpGet]
            [Route("UserProfile/DownloadLoi")]
            public async Task<IActionResult> DownloadLoi()
            {
                var userSapId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (string.IsNullOrEmpty(userSapId))
                    return Unauthorized();

                var user = await _context.Users.FindAsync(userSapId);
                if (user == null)
                    return NotFound();

                var name = ($"{user.FirstName ?? ""} {user.LastName ?? ""}").Trim();
                byte[] pdfBytes = GenerateLoiPdf(name, user.SapId, user);
                return File(pdfBytes, "application/pdf", "LetterOfIntent.pdf");
            }

            // --- PDF Generation Helper (to be implemented) ---
            private byte[] GenerateLoiPdf(string name, string sapId, User user)
            {
                // Path to the template
                var templatePath = Path.Combine(_env.WebRootPath, "templates", "LOI-template.pdf");
                using (var docReader = DocLib.Instance.GetDocReader(System.IO.File.ReadAllBytes(templatePath), new PageDimensions(2480, 3508))) // A4 at 300dpi
                {
                    var pageReader = docReader.GetPageReader(0);
                    var width = pageReader.GetPageWidth();
                    var height = pageReader.GetPageHeight();
                    var rawBytes = pageReader.GetImage(); // BGRA
                    // Convert BGRA to RGBA for ImageSharp
                    var rgbaBytes = new byte[width * height * 4];
                    for (int i = 0; i < width * height; i++)
                    {
                        rgbaBytes[i * 4 + 0] = rawBytes[i * 4 + 2]; // R
                        rgbaBytes[i * 4 + 1] = rawBytes[i * 4 + 1]; // G
                        rgbaBytes[i * 4 + 2] = rawBytes[i * 4 + 0]; // B
                        rgbaBytes[i * 4 + 3] = rawBytes[i * 4 + 3]; // A
                    }
                    using (var image = SixLabors.ImageSharp.Image.LoadPixelData<Rgba32>(rgbaBytes, width, height))
                    {
                        // Create a new white background image and draw the template image onto it
                        using (var flattened = new SixLabors.ImageSharp.Image<Rgba32>(image.Width, image.Height, SixLabors.ImageSharp.Color.White))
                        {
                            flattened.Mutate(ctx => ctx.DrawImage(image, new Point(0, 0), 1f));
                            // Overlay name and SAP ID
                            // Use Times New Roman font
                            Font font;
                            try
                            {
                                var timesFont = SystemFonts.Get("Times New Roman");
                                font = timesFont.CreateFont(60, FontStyle.Regular);
                            }
                            catch
                            {
                                font = SystemFonts.CreateFont("Arial", 60, FontStyle.Regular);
                            }
                            var color = SixLabors.ImageSharp.Color.Black;
                            var nameText = name ?? "";
                            var sapIdText = sapId ?? "";
                            // Category short form logic
                            string GetCategoryShortForm(string category)
                            {
                                if (string.IsNullOrWhiteSpace(category)) return "";
                                var lower = category.ToLower();
                                if (lower.Contains("software development")) return "SD Internship";
                                if (lower.Contains("bfsi")) return "BFSI";
                                if (lower.Contains("digital marketing")) return "DM Internship";
                                if (lower.Contains("it internship")) return "IT Internship";
                                if (lower.Contains("web development")) return "WD Internship";
                                if (lower.Contains("data analyst")) return "DA Internship";
                                if (lower.Contains("ai")) return "AI";
                                if (lower.Contains("cybersecurity")) return "Cybersecurity";
                                // Default: use initials
                                return string.Join("", category.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => char.ToUpper(w[0])));
                            }
                            var categoryShort = GetCategoryShortForm(user?.Category ?? "");
                            var startFromText = user?.InternshipStartDate.HasValue == true ? $"Start From: {user.InternshipStartDate:dd MMM yyyy}" : "";
                            var annexureText = user?.InternshipTenure.HasValue == true ? $" {user.InternshipTenure} months" : "";
                            var today = DateTime.Now.ToString("dd MMMM yyyy");
                            var datePos = new PointF(327 + 150, 521 + 100 - 100); // date (unchanged)
                            var namePos1 = new PointF(217 + 150 - 20, 565 + 100 - 100 + 20 + 30); // name (first occurrence) down by 20 more
                            var namePos2 = new PointF(269 + 150 + 100, 698 + 100 + 250 - 50 - 30); // name (second occurrence) up by 20 more
                            // Adjusted overlay positions for specific phrases in the template
                            // These positions may need fine-tuning based on the actual template
                            // Place the category short form after 'selected as a' in the template
                            var categoryShortPos = new PointF(1100, 1120); // Adjusted for 'selected as a'
                            var startFromPos = new PointF(1200, 1350); // Example: after 'scheduled to start from'
                            var annexurePos = new PointF(1200, 1500); // Example: after 'effective for'
                            flattened.Mutate(ctx =>
                            {
                                ctx.DrawText(today, font, color, datePos);
                                ctx.DrawText(nameText, font, color, namePos1);
                                ctx.DrawText(nameText, font, color, namePos2);
                                ctx.DrawText(categoryShort, font, color, categoryShortPos);
                                if (!string.IsNullOrEmpty(startFromText))
                                    ctx.DrawText(startFromText, font, color, startFromPos);
                                if (!string.IsNullOrEmpty(annexureText))
                                    ctx.DrawText(annexureText, font, color, annexurePos);
                            });
                            // Convert image to PDF using QuestPDF
                            using (var ms = new MemoryStream())
                            {
                                flattened.SaveAsJpeg(ms);
                                ms.Position = 0;
                                var imageBytes = ms.ToArray();
                                var pdfBytes = QuestPDF.Fluent.Document.Create(container =>
                                {
                                    container.Page(page =>
                                    {
                                        page.Size(PageSizes.A4);
                                        page.Margin(0);
                                        page.Content().Image(imageBytes, ImageScaling.FitArea);
                                    });
                                }).GeneratePdf();
                                return pdfBytes;
                            }
                        }
                    }
                }
            }
        }
    }
