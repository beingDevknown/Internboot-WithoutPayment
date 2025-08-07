using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using OnlineAssessment.Web.Models;
using OnlineAssessment.Web.Services;
using OnlineAssessment.Web.Helpers;
using System.Security.Claims;
using System.Data.Common;
using Pomelo.EntityFrameworkCore.MySql.Infrastructure;
using Newtonsoft.Json;
using System.Text;
using System.Text.Json;

namespace OnlineAssessment.Web.Controllers
{
    [Authorize]
    public class PaymentController : Controller
    {
        private readonly AppDbContext _context;
        private readonly ILogger<PaymentController> _logger;
        private readonly IEmailService _emailService;

        public PaymentController(AppDbContext context, ILogger<PaymentController> logger, IEmailService emailService)
        {
            _context = context;
            _logger = logger;
            _emailService = emailService;
        }

        [HttpGet]
        [Authorize]
        public async Task<IActionResult> Index(int? testId = null, string? date = null, string? startTime = null, string? endTime = null, int? slotNumber = null, string? userSapIdParam = null)
        {
            // Check if user is authenticated
            var userSapId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            if (string.IsNullOrEmpty(userSapId))
            {
                return RedirectToAction("Login", "Auth");
            }

            var user = await _context.Users.FindAsync(userSapId);
            if (user == null)
            {
                return RedirectToAction("Login", "Auth");
            }

            // Store the booking details in Session for use after payment
            if (testId.HasValue)
            {
                HttpContext.Session.SetInt32("PendingTestId", testId.Value);
                _logger.LogInformation($"[SessionSet] PendingTestId: {testId.Value}");
            }
            if (!string.IsNullOrEmpty(date)) {
                HttpContext.Session.SetString("PendingDate", date);
                _logger.LogInformation($"[SessionSet] PendingDate: {date}");
            }
            if (!string.IsNullOrEmpty(startTime)) {
                HttpContext.Session.SetString("PendingStartTime", startTime);
                _logger.LogInformation($"[SessionSet] PendingStartTime: {startTime}");
            }
            if (!string.IsNullOrEmpty(endTime)) {
                HttpContext.Session.SetString("PendingEndTime", endTime);
                _logger.LogInformation($"[SessionSet] PendingEndTime: {endTime}");
            }

            // Store the user SAP ID in the session
            HttpContext.Session.SetString("PendingUserSapId", userSapId);
            _logger.LogInformation($"[SessionSet] PendingUserSapId: {userSapId}");
            if (slotNumber.HasValue) {
                HttpContext.Session.SetInt32("PendingSlotNumber", slotNumber.Value);
                _logger.LogInformation($"[SessionSet] PendingSlotNumber: {slotNumber.Value}");
            }
            if (!string.IsNullOrEmpty(userSapIdParam)) {
                HttpContext.Session.SetString("PendingUserSapId", userSapIdParam);
                _logger.LogInformation($"[SessionSet] PendingUserSapId: {userSapIdParam}");
            }
            // Clear any retake-related session variables
            HttpContext.Session.Remove("IsReattempt");
            _logger.LogInformation("[SessionSet] Cleared IsReattempt");
            // Log all session values after setting
            _logger.LogInformation($"[SessionSet] Summary: PendingTestId={HttpContext.Session.GetInt32("PendingTestId")}, PendingDate={HttpContext.Session.GetString("PendingDate")}, PendingStartTime={HttpContext.Session.GetString("PendingStartTime")}, PendingEndTime={HttpContext.Session.GetString("PendingEndTime")}, PendingSlotNumber={HttpContext.Session.GetInt32("PendingSlotNumber")}, PendingUserSapId={HttpContext.Session.GetString("PendingUserSapId")}");


            // No need to keep Session values as they persist until cleared or expired.

            // Get the specific test if provided, otherwise get the first test
            Test test;
            if (testId.HasValue)
            {
                test = await _context.Tests.FindAsync(testId.Value);
            }
            else
            {
                test = await _context.Tests.FirstOrDefaultAsync();
            }

            if (test == null)
            {
                // Create a default test if none exists
                test = new Test
                {
                    Title = "General Assessment Test",
                    Description = "This is a general assessment test for candidates.",
                    DurationMinutes = 60,
                    MaxAttempts = 1
                };
            }

            ViewBag.Test = test;
            ViewBag.Amount = test.Price; // Use the test's price instead of hardcoded value
            ViewBag.UserName = user.FirstName + " " + user.LastName;
            ViewBag.IsAdditionalSlot = true; // This is for booking an additional slot

            return View();
        }

        // All RazorpayService and Razorpay logic has been removed from this controller.

        [AcceptVerbs("GET", "POST")]
        [Route("Payment/Success")]
        [AllowAnonymous] // Allow anonymous access for Razorpay callbacks and redirects
        public async Task<IActionResult> Success(string txnid = null, string status = null)
        {
            _logger.LogInformation("Payment success callback received with txnid: {TxnId}, status: {Status}", txnid, status);

            // Try to fetch the pending booking using multiple strategies
            _logger.LogInformation("Payment success callback received with txnid: {TxnId}, status: {Status}", txnid, status);

            TestBooking booking = null;

            // Strategy 1: Try to find by transaction ID
            if (!string.IsNullOrEmpty(txnid))
            {
                _logger.LogInformation("Looking for booking with transaction ID: {TxnId}", txnid);
                booking = await _context.TestBookings.FirstOrDefaultAsync(b => b.TransactionId == txnid);

                if (booking != null)
                {
                    _logger.LogInformation("Found booking by transaction ID: BookingId={BookingId}, TestId={TestId}, UserSapId={UserSapId}",
                        booking.Id, booking.TestId, booking.UserSapId);
                }
                else
                {
                    _logger.LogInformation("No booking found by transaction ID match");
                }
            }

            // Strategy 2: Try to find by user ID and pending status
            if (booking == null)
            {
                // Get the user ID from the session or claims
                string userSapId = null;
                if (User.Identity?.IsAuthenticated == true)
                {
                    userSapId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                    _logger.LogInformation("Got user SAP ID from claims: {UserSapId}", userSapId);
                }
                else
                {
                    userSapId = HttpContext.Session.GetString("PendingUserSapId");
                    _logger.LogInformation("Got user SAP ID from session: {UserSapId}", userSapId);
                }

                if (!string.IsNullOrEmpty(userSapId))
                {
                    var bookingsByUser = await _context.TestBookings
                        .Where(b => b.Status == "Pending" && b.UserSapId == userSapId)
                        .OrderByDescending(b => b.BookedAt)
                        .ToListAsync();

                    if (bookingsByUser.Any())
                    {
                        booking = bookingsByUser.First();
                        _logger.LogInformation("Found booking by user ID: BookingId={BookingId}, TestId={TestId}, UserSapId={UserSapId}",
                            booking.Id, booking.TestId, booking.UserSapId);
                    }
                    else
                    {
                        _logger.LogInformation("No bookings found by user ID match");
                    }
                }
            }

            // Strategy 3: Try to find by test ID from session
            if (booking == null)
            {
                var pendingTestId = HttpContext.Session.GetInt32("PendingTestId");
                if (pendingTestId.HasValue)
                {
                    _logger.LogInformation("Got test ID from session: {TestId}", pendingTestId.Value);

                    var bookingsByTest = await _context.TestBookings
                        .Where(b => b.Status == "Pending" && b.TestId == pendingTestId.Value)
                        .OrderByDescending(b => b.BookedAt)
                        .ToListAsync();

                    if (bookingsByTest.Any())
                    {
                        booking = bookingsByTest.First();
                        _logger.LogInformation("Found booking by test ID: BookingId={BookingId}, TestId={TestId}, UserSapId={UserSapId}",
                            booking.Id, booking.TestId, booking.UserSapId);
                    }
                    else
                    {
                        _logger.LogInformation("No bookings found by test ID match");
                    }
                }
            }

            // Strategy 4: Last resort - get the most recent pending booking
            if (booking == null)
            {
                _logger.LogWarning("No booking found with specific criteria, trying to find most recent pending booking");

                booking = await _context.TestBookings
                    .Where(b => b.Status == "Pending")
                    .OrderByDescending(b => b.BookedAt)
                    .FirstOrDefaultAsync();

                if (booking != null)
                {
                    _logger.LogInformation("Found most recent pending booking as fallback: BookingId={BookingId}, UserSapId={UserSapId}, TestId={TestId}, Status={Status}",
                        booking.Id, booking.UserSapId, booking.TestId, booking.Status);
                }
            }

            // If we found a booking, update it
            if (booking != null)
            {
                // Update the transaction ID if it's not already set
                if (string.IsNullOrEmpty(booking.TransactionId) && !string.IsNullOrEmpty(txnid))
                {
                    booking.TransactionId = txnid;
                    _logger.LogInformation("Updated transaction ID for booking {BookingId} to {TxnId}", booking.Id, txnid);
                }

                _logger.LogInformation("Processing booking: BookingId={BookingId}, TestId={TestId}, UserSapId={UserSapId}, Status={Status}",
                    booking.Id, booking.TestId, booking.UserSapId, booking.Status);

                    // CRITICAL FIX: Verify payment status before marking as completed
                    // Check if the payment status is successful
                    bool isPaymentSuccessful = false;

                    // First check the status parameter if provided
                    if (!string.IsNullOrEmpty(status))
                    {
                        isPaymentSuccessful = status.Equals("success", StringComparison.OrdinalIgnoreCase);
                        _logger.LogInformation("Payment status from callback parameter: {Status}, isSuccessful: {IsSuccessful}",
                            status, isPaymentSuccessful);
                    }

                    // If transaction ID is provided, verify with Razorpay
                    if (!string.IsNullOrEmpty(txnid))
                    {
                        // var paymentStatus = await _razorpayService.VerifyPaymentStatusAsync(txnid); // Removed RazorpayService
                        // isPaymentSuccessful = paymentStatus.Equals("captured", StringComparison.OrdinalIgnoreCase) ||
                        //                      paymentStatus.Equals("authorized", StringComparison.OrdinalIgnoreCase); // Removed RazorpayService
                        _logger.LogInformation("Payment status from Razorpay for payment ID {PaymentId}: {Status}, isSuccessful: {IsSuccessful}",
                            txnid, "N/A", isPaymentSuccessful); // Removed RazorpayService
                    }

                    if (isPaymentSuccessful)
                    {
                        // CRITICAL FIX: Mark as Confirmed instead of Completed
                        // Confirmed status means the payment is successful and the test is available to take
                        _logger.LogInformation("Updating booking status from {OldStatus} to Confirmed for BookingId={BookingId}", booking.Status, booking.Id);
                        booking.Status = "Confirmed";
                        booking.UpdatedAt = Utilities.TimeZoneHelper.GetCurrentIstTime();
                        booking.StatusReason = "Payment confirmed";

                        // Check if this is a retake booking
                        var isReattemptSessionValue = HttpContext.Session.GetString("IsReattempt");
                        if (!string.IsNullOrEmpty(isReattemptSessionValue) && isReattemptSessionValue.Equals("true", StringComparison.OrdinalIgnoreCase))
                        {
                            // IsRetake flag removed
                            _logger.LogInformation("Retake flag is now stored in TempData/Session instead of database");
                        }

                        try {
                            var result = await _context.SaveChangesAsync();
                            _logger.LogInformation("Updated booking status to Completed for BookingId={BookingId}, SaveChanges result: {Result}", booking.Id, result);

                            // Double-check that the status was actually updated
                            var updatedBooking = await _context.TestBookings.FindAsync(booking.Id);
                            if (updatedBooking != null) {
                                _logger.LogInformation("After update, booking {BookingId} status is now: {Status}", updatedBooking.Id, updatedBooking.Status);
                            } else {
                                _logger.LogWarning("Could not find booking {BookingId} after update");
                            }
                        } catch (Exception ex) {
                            _logger.LogError(ex, "Error updating booking status to Completed for BookingId={BookingId}", booking.Id);
                            return RedirectToAction("Failure", new { error = "Error updating booking status" });
                        }
                    }
                    else
                    {
                        // If payment status is not successful, mark as failed
                        _logger.LogWarning("Payment verification failed. Marking booking as Failed");
                        booking.Status = "Failed";

                        try {
                            await _context.SaveChangesAsync();
                            _logger.LogInformation("Updated booking status to Failed for BookingId={BookingId}", booking.Id);
                        } catch (Exception ex) {
                            _logger.LogError(ex, "Error updating booking status to Failed for BookingId={BookingId}", booking.Id);
                        }

                        return RedirectToAction("Failure", new { error = "Payment verification failed" });
                    }

                    // Get the test to use its price
                    var test = await _context.Tests.FindAsync(booking.TestId);
                    if (test == null)
                    {
                        _logger.LogError("Test not found for TestId: {TestId} in booking {BookingId} during success processing", booking.TestId, booking.Id);
                        return RedirectToAction("Failure", new { error = "Test not found" });
                    }
                    decimal amount = test.Price;

                    // Create payment record
                    var payment = new Payment
                    {
                        UserSapId = booking.UserSapId,
                        Amount = amount,
                        Currency = "INR",
                        Status = booking.Status, // Use the booking status (Completed or Failed)
                        CreatedAt = Utilities.TimeZoneHelper.GetCurrentIstTime(),
                        PaidAt = booking.Status == "Completed" ? Utilities.TimeZoneHelper.GetCurrentIstTime() : null, // Only set PaidAt if payment was completed
                        TransactionId = txnid
                    };
                    _context.Payments.Add(payment);
                    await _context.SaveChangesAsync();
                    _logger.LogInformation("Created payment record with status {Status} for BookingId={BookingId}, PaymentId={PaymentId}",
                        payment.Status, booking.Id, payment.Id);

                    // Store booking info in TempData for the MyBookings action
                    TempData["BookedTestId"] = booking.TestId;
                    TempData["JustPaid"] = true;

                    // Check if this is a retake booking
                    bool isReattempt = false;
                    var isReattemptSession = HttpContext.Session.GetString("IsReattempt");
                    if (!string.IsNullOrEmpty(isReattemptSession) && isReattemptSession.Equals("true", StringComparison.OrdinalIgnoreCase))
                    {
                        isReattempt = true;
                        TempData["IsRetakeBooking"] = true;
                        _logger.LogInformation($"Set IsRetakeBooking flag in TempData for test {booking.TestId}");

                        // Also set booking-specific TempData
                        TempData[$"IsRetakeBooking_{booking.Id}"] = "True";
                        TempData[$"RetakeTestId_{booking.Id}"] = booking.TestId.ToString();
                        _logger.LogInformation($"Set IsRetakeBooking_{booking.Id}=True and RetakeTestId_{booking.Id}={booking.TestId} in TempData");

                        // Store in session for persistence across requests
                        HttpContext.Session.SetString($"RetakeBooking_{booking.Id}", "true");
                        HttpContext.Session.SetString($"RetakeBookingTestId_{booking.Id}", booking.TestId.ToString());
                        HttpContext.Session.SetString($"RetakeTest_{booking.TestId}", "true");
                        _logger.LogInformation($"Set RetakeBooking_{booking.Id}=true, RetakeBookingTestId_{booking.Id}={booking.TestId}, and RetakeTest_{booking.TestId}=true in session");
                    }

                    _logger.LogInformation($"Stored BookedTestId={booking.TestId} in TempData, IsReattempt={isReattempt}");

                    // Send payment receipt email
                    await SendPaymentReceiptEmail(booking.UserSapId, booking.TestId, booking, payment);

                    TempData["SuccessMessage"] = "Payment successful! Your booking has been completed. You can now start your test.";

                    // Clean up payment session values
                    HttpContext.Session.Remove("PendingTestId");
                    HttpContext.Session.Remove("PendingDate");
                    HttpContext.Session.Remove("PendingStartTime");
                    HttpContext.Session.Remove("PendingEndTime");
                    HttpContext.Session.Remove("PendingSlotNumber");
                    HttpContext.Session.Remove("PendingUserSapId");
                    HttpContext.Session.Remove("IsReattempt");
                    _logger.LogInformation("[SessionCleanup] Cleared all payment-related session values after payment success.");

                    // Redirect to MyBookings page to show the booked test with Start Test button
                    _logger.LogInformation($"Redirecting to MyBookings page after successful payment for test {booking.TestId}");
                    return RedirectToAction("MyBookings", "Test", new { fromPayment = true });
                }


            // For GET requests without a specific booking, redirect to MyBookings
            TempData["SuccessMessage"] = "Payment successful! You can now access your scheduled test.";

            // Clean up payment session values
            HttpContext.Session.Remove("PendingTestId");
            HttpContext.Session.Remove("PendingDate");
            HttpContext.Session.Remove("PendingStartTime");
            HttpContext.Session.Remove("PendingEndTime");
            HttpContext.Session.Remove("PendingSlotNumber");
            HttpContext.Session.Remove("PendingUserSapId");
            HttpContext.Session.Remove("IsReattempt");
            _logger.LogInformation("[SessionCleanup] Cleared all payment-related session values after payment success.");

            // Redirect to MyBookings page to show all booked tests
            _logger.LogInformation("Redirecting to MyBookings page after successful payment (fallback case)");
            return RedirectToAction("MyBookings", "Test", new { fromPayment = true });
        }

        [HttpGet]
        [Route("Payment/ReturnToBooking")]
        [AllowAnonymous] // Allow anonymous access for payment gateway returns
        public async Task<IActionResult> ReturnToBooking(string testId = null)
        {
            _logger.LogInformation("Return to Booking button clicked. TestId: {TestId}", testId);

            // Try to get the test ID from the query parameter or session
            int? pendingTestId = null;

            // First try to parse the testId from the query parameter
            if (!string.IsNullOrEmpty(testId) && int.TryParse(testId, out int parsedTestId))
            {
                pendingTestId = parsedTestId;
                _logger.LogInformation("Using testId {TestId} from query parameter", pendingTestId);
            }
            else
            {
                // If not available in the query, try to get it from the session
                pendingTestId = HttpContext.Session.GetInt32("PendingTestId");
                _logger.LogInformation("Using testId {TestId} from session", pendingTestId);
            }

            // Get the user SAP ID from session or claims
            string userSapId = HttpContext.Session.GetString("PendingUserSapId");
            if (string.IsNullOrEmpty(userSapId) && User.Identity?.IsAuthenticated == true)
            {
                userSapId = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                if (!string.IsNullOrEmpty(userSapId))
                {
                    _logger.LogInformation("Using userSapId {UserSapId} from claims", userSapId);
                }
            }

            // If we have both testId and userSapId, try to find and update any pending bookings
            if (pendingTestId.HasValue && !string.IsNullOrEmpty(userSapId))
            {
                try
                {
                    // Find any pending bookings for this test and user
                    var pendingBookings = await _context.TestBookings
                        .Where(b => b.TestId == pendingTestId.Value && b.UserSapId == userSapId &&
                               (b.Status == "Pending" || b.Status == "Processing"))
                        .ToListAsync();

                    // Mark all pending bookings as Abandoned
                    foreach (var booking in pendingBookings)
                    {
                        booking.Status = "Abandoned";
                        booking.StatusReason = "User returned from payment gateway without completing payment";
                        booking.UpdatedAt = Utilities.TimeZoneHelper.GetCurrentIstTime();
                        _logger.LogInformation("Updated booking status to Abandoned for BookingId: {BookingId}", booking.Id);
                    }

                    if (pendingBookings.Any())
                    {
                        await _context.SaveChangesAsync();
                        _logger.LogInformation("Successfully updated {Count} bookings to Abandoned status", pendingBookings.Count);
                    }
                    else
                    {
                        _logger.LogWarning("No pending bookings found for test {TestId} and user {UserSapId}", pendingTestId, userSapId);
                    }
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "Error updating booking status to Abandoned");
                }
            }
            else
            {
                _logger.LogWarning("Missing testId or userSapId. Cannot update booking status. TestId: {TestId}, UserSapId: {UserSapId}",
                    pendingTestId, userSapId ?? "null");
            }

            // Clean up payment session values
            HttpContext.Session.Remove("PendingTestId");
            HttpContext.Session.Remove("PendingDate");
            HttpContext.Session.Remove("PendingStartTime");
            HttpContext.Session.Remove("PendingEndTime");
            HttpContext.Session.Remove("PendingSlotNumber");
            HttpContext.Session.Remove("PendingUserSapId");
            HttpContext.Session.Remove("IsReattempt");
            _logger.LogInformation("[SessionCleanup] Cleared all payment-related session values after returning from payment gateway.");

            // Redirect to BookSlot page with the test ID if available
            if (pendingTestId.HasValue)
            {
                _logger.LogInformation("Redirecting to BookSlot page for test {TestId}", pendingTestId.Value);
                return RedirectToAction("BookSlot", "Test", new { id = pendingTestId.Value });
            }
            else
            {
                _logger.LogInformation("Redirecting to BookSlot page without test ID");
                return RedirectToAction("BookSlot", "Test");
            }
        }

        [AcceptVerbs("GET", "POST")]
        [Route("Payment/Failure")]
        [AllowAnonymous] // Allow anonymous access for Razorpay callbacks and redirects
        public async Task<IActionResult> Failure(string txnid = null, string testId = null, string status = null, string error = null)
        {
            _logger.LogWarning("Payment failure callback received via GET, txnid: {TxnId}, testId: {TestId}, status: {Status}, error: {Error}",
                txnid, testId, status, error);

            try
            {
                // Get user SAP ID from session
                var userSapId = HttpContext.Session.GetString("PendingUserSapId");
                if (string.IsNullOrEmpty(userSapId))
                {
                    _logger.LogWarning("No user SAP ID found in session");
                    TempData["ErrorMessage"] = "Session expired. Please try booking again.";
                    return RedirectToAction("Index", "Test");
                }

                // Validate user exists
                var user = await _context.Users.FindAsync(userSapId);
                if (user == null)
                {
                    // Try to find in SpecialUsers if not found in Users
                    var specialUser = await _context.SpecialUsers.FindAsync(userSapId);
                    if (specialUser == null)
                    {
                        _logger.LogError("User not found for UserSapId: {UserSapId}", userSapId);
                        TempData["ErrorMessage"] = "User not found";
                        return RedirectToAction("Index", "Test");
                    }
                }

                // Get test ID from session if not provided
                if (string.IsNullOrEmpty(testId))
                {
                    testId = HttpContext.Session.GetString("PendingTestId");
                    _logger.LogInformation("Using testId {TestId} from session", testId);
                }

                if (string.IsNullOrEmpty(testId))
                {
                    _logger.LogWarning("No test ID found in session or parameters");
                    TempData["ErrorMessage"] = "Test information not found. Please try booking again.";
                    return RedirectToAction("Index", "Test");
                }

                // Generate a transaction ID if none exists
                if (string.IsNullOrEmpty(txnid))
                {
                    // txnid = _razorpayService.GenerateTransactionId(); // Removed RazorpayService
                    _logger.LogInformation("Generated new transaction ID: {TxnId} for failed payment", txnid);
                }

                // Get the test to use its price
                var test = await _context.Tests.FindAsync(int.Parse(testId));
                if (test == null)
                {
                    _logger.LogError("Test not found for TestId: {TestId} during failure processing", testId);
                    TempData["ErrorMessage"] = "Test not found";
                    return RedirectToAction("Index", "Test");
                }
                decimal amount = test.Price;

                // Create payment record
                var payment = new Payment
                {
                    UserSapId = userSapId,
                    Amount = amount,
                    Currency = "INR",
                    Status = "Failed",
                    CreatedAt = Utilities.TimeZoneHelper.GetCurrentIstTime(),
                    TransactionId = txnid
                };

                _context.Payments.Add(payment);
                await _context.SaveChangesAsync();
                _logger.LogInformation("Created failed payment record with ID: {PaymentId}", payment.Id);

                // Clear session data
                HttpContext.Session.Remove("PendingTestId");
                HttpContext.Session.Remove("PendingUserSapId");

                TempData["ErrorMessage"] = error ?? "Payment failed. Please try again.";
                return RedirectToAction("Index", "Test");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error updating booking status to Failed or creating failed payment record");
                TempData["ErrorMessage"] = "An error occurred while processing the payment failure. Please try again.";
                return RedirectToAction("Index", "Test");
            }
        }

        private async Task SendPaymentReceiptEmail(string userSapId, int testId, TestBooking booking, Payment payment)
        {
            try
            {
                // Get user details
                var user = await _context.Users.FindAsync(userSapId);
                if (user == null)
                {
                    _logger.LogWarning("Cannot send payment receipt email: User not found with SapId {UserSapId}", userSapId);
                    return;
                }

                // Get test details
                var test = await _context.Tests.FindAsync(testId);
                if (test == null)
                {
                    _logger.LogWarning("Cannot send payment receipt email: Test not found with ID {TestId}", testId);
                    return;
                }

                // Format dates and times
                string bookingDate = booking.BookingDate.HasValue ? booking.BookingDate.Value.ToString("dddd, MMMM d, yyyy") : DateTime.Today.ToString("dddd, MMMM d, yyyy");
                string startTime = booking.StartTime.HasValue ? booking.StartTime.Value.ToString("h:mm tt") : "Anytime";
                string endTime = booking.EndTime.HasValue ? booking.EndTime.Value.ToString("h:mm tt") : "Anytime";

                // Generate a transaction ID using the helper method
                string transactionId = $"TXN-{payment.Id}-{Guid.NewGuid().ToString().Substring(0, 10)}"; // Changed to generate new GUID

                // Send the email
                await _emailService.SendPaymentReceiptEmailAsync(
                    user.Email,
                    user.Username,
                    payment.Amount,
                    test.Title,
                    bookingDate,
                    startTime,
                    endTime,
                    transactionId
                );

                _logger.LogInformation("Payment receipt email sent to {Email} for test {TestId}", user.Email, testId);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error sending payment receipt email for user {UserSapId} and test {TestId}", userSapId, testId);
            }
        }
    }
}
