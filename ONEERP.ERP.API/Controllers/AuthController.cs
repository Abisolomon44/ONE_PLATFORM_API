using FluentValidation;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ONEERP.ERP.API.DTOs;
using ONEERP.ERP.API.Services;
using ONEERP.Shared.Models;

namespace ONEERP.ERP.API.Controllers;

[Route("api/auth")]
public class AuthController : BaseController
{
    private readonly IAuthService _authService;
    private readonly ICurrentUser _currentUser;
    private readonly IPasswordResetService _passwordResetService;
    private readonly IValidator<LoginRequest> _loginValidator;
    private readonly IValidator<RefreshTokenRequest> _refreshValidator;
    private readonly IValidator<ForgotPasswordRequest> _forgotPasswordValidator;

    public AuthController(
        IAuthService authService,
        ICurrentUser currentUser,
        IPasswordResetService passwordResetService,
        IValidator<LoginRequest> loginValidator,
        IValidator<RefreshTokenRequest> refreshValidator,
        IValidator<ForgotPasswordRequest> forgotPasswordValidator)
    {
        _authService = authService;
        _currentUser = currentUser;
        _passwordResetService = passwordResetService;
        _loginValidator = loginValidator;
        _refreshValidator = refreshValidator;
        _forgotPasswordValidator = forgotPasswordValidator;
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), 200)]
    public async Task<IActionResult> Login([FromBody] LoginRequest request)
    {
        var errors = await ValidateAsync(_loginValidator, request);
        if (errors.Count > 0)
            return BadRequest(ApiResponse<LoginResponse>.Fail("Validation failed", errors));

        var response = await _authService.LoginAsync(request.Username, request.Password, request.TenantCode);
        return Ok(ApiResponse<LoginResponse>.Ok(response, "Login successful"));
    }

    [HttpPost("refresh")]
    [AllowAnonymous]
    [ProducesResponseType(typeof(ApiResponse<LoginResponse>), 200)]
    public async Task<IActionResult> Refresh([FromBody] RefreshTokenRequest request)
    {
        var errors = await ValidateAsync(_refreshValidator, request);
        if (errors.Count > 0)
            return BadRequest(ApiResponse<LoginResponse>.Fail("Validation failed", errors));

        var response = await _authService.RefreshAsync(request.Username, request.RefreshToken, request.CompanyId, request.TenantCode);
        return Ok(ApiResponse<LoginResponse>.Ok(response, "Token refreshed"));
    }

    [HttpGet("companies")]
    [Authorize]
    public async Task<IActionResult> Companies()
        => Ok(ApiResponse<IReadOnlyList<CompanyChoiceDto>>.Ok(
            await _authService.GetSelectableCompaniesAsync(_currentUser.UserId)));

    [HttpPost("switch-company")]
    [Authorize]
    public async Task<IActionResult> SwitchCompany([FromBody] SwitchCompanyRequest request)
    {
        if (request.CompanyId <= 0) return BadRequest(ApiResponse.Fail("Invalid company."));
        var token = Request.Headers["X-Refresh-Token"].ToString();
        if (string.IsNullOrWhiteSpace(token)) return BadRequest(ApiResponse.Fail("Session token is required."));
        var response = await _authService.SwitchCompanyAsync(
            _currentUser.UserId, _currentUser.TenantId, _currentUser.Username, token, request.CompanyId);
        return Ok(ApiResponse<LoginResponse>.Ok(response));
    }

    [HttpPost("logout")]
    [Authorize]
    public async Task<IActionResult> Logout([FromBody] RefreshTokenRequest request)
    {
        await _authService.LogoutAsync(request.RefreshToken);
        return Ok(ApiResponse.Ok("Logged out successfully"));
    }

    [HttpGet("session")]
    [Authorize]
    public IActionResult Session() => Ok(ApiResponse.Ok("Session active"));

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    public async Task<IActionResult> ForgotPassword([FromBody] ForgotPasswordRequest request)
    {
        var errors = await ValidateAsync(_forgotPasswordValidator, request);
        if (errors.Count > 0)
            return BadRequest(ApiResponse.Fail("Validation failed", errors));

        await _passwordResetService.ForgotPasswordAsync(request.Username, request.NewPassword);

        // Generic response — never reveals whether the username exists.
        return Ok(ApiResponse.Ok("If an account exists, the password has been reset. Please sign in with your new password."));
    }
}
