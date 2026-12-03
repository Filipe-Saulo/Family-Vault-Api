using System.Globalization;
using System.Resources;

namespace FamilyVaultApi.Resources
{
    // Textos que chegam a uma pessoa, no idioma da requisição (CurrentUICulture, definida pelo Accept-Language).
    // O resx neutro (Messages.resx) é o português; Messages.en.resx, o inglês. Acesso estático para os Services
    // não precisarem de injeção. Propriedade pública e estática também serve ao ErrorMessageResourceName dos DTOs.
    public static class Messages
    {
        private static readonly ResourceManager Manager = new("FamilyVaultApi.Resources.Messages", typeof(Messages).Assembly);

        public static readonly CultureInfo PortugueseCulture = CultureInfo.GetCultureInfo("pt-BR");

        public static string Get(string name, CultureInfo? culture = null)
            => Manager.GetString(name, culture ?? CultureInfo.CurrentUICulture) ?? name;

        private static string Format(string name, params object[] args)
            => string.Format(CultureInfo.CurrentUICulture, Get(name), args);

        public static string RequestSucceeded => Get(nameof(RequestSucceeded));

        public static string ResourceCreated => Get(nameof(ResourceCreated));

        public static string RequestAccepted => Get(nameof(RequestAccepted));

        public static string RequestSucceededNoContent => Get(nameof(RequestSucceededNoContent));

        public static string InvalidRequest => Get(nameof(InvalidRequest));

        public static string ResourceNotFound => Get(nameof(ResourceNotFound));

        public static string InternalServerError => Get(nameof(InternalServerError));

        public static string DefaultResponse => Get(nameof(DefaultResponse));

        public static string NullBody => Get(nameof(NullBody));

        public static string RecordNotFound(object a0, object a1) => Format(nameof(RecordNotFound), a0, a1);

        public static string AccessDenied => Get(nameof(AccessDenied));

        public static string ForbiddenResource => Get(nameof(ForbiddenResource));

        public static string InvalidRequestBody => Get(nameof(InvalidRequestBody));

        public static string InvalidFieldValue(object a0) => Format(nameof(InvalidFieldValue), a0);

        public static string RequestTooLarge => Get(nameof(RequestTooLarge));

        public static string RelatedRecordsConflict => Get(nameof(RelatedRecordsConflict));

        public static string TooManyRequests(object a0) => Format(nameof(TooManyRequests), a0);

        public static string DemoReadOnly => Get(nameof(DemoReadOnly));

        public static string EntityCategory => Get(nameof(EntityCategory));

        public static string EntityTransaction => Get(nameof(EntityTransaction));

        public static string EntityUser => Get(nameof(EntityUser));

        public static string EntityPurpose => Get(nameof(EntityPurpose));

        public static string EntityTransactionType => Get(nameof(EntityTransactionType));

        public static string EntityCharge => Get(nameof(EntityCharge));

        public static string EntityDocument => Get(nameof(EntityDocument));

        public static string EntityScan => Get(nameof(EntityScan));

        public static string EntityIgnoredSender => Get(nameof(EntityIgnoredSender));

        public static string EntityMcpToken => Get(nameof(EntityMcpToken));

        public static string EntityPermission => Get(nameof(EntityPermission));

        public static string RegistrationCodeAccepted => Get(nameof(RegistrationCodeAccepted));

        public static string UserRegistered => Get(nameof(UserRegistered));

        public static string LoginSucceeded => Get(nameof(LoginSucceeded));

        public static string LogoutSucceeded => Get(nameof(LogoutSucceeded));

        public static string RefreshTokenNotFound => Get(nameof(RefreshTokenNotFound));

        public static string InvalidToken => Get(nameof(InvalidToken));

        public static string FileTooLarge(object a0) => Format(nameof(FileTooLarge), a0);

        public static string ResetCodeAccepted => Get(nameof(ResetCodeAccepted));

        public static string PasswordChanged => Get(nameof(PasswordChanged));

        public static string PasswordChangedSignInAgain => Get(nameof(PasswordChangedSignInAgain));

        public static string TransactionUpdated => Get(nameof(TransactionUpdated));

        public static string TransactionRemoved => Get(nameof(TransactionRemoved));

        public static string CategoryUpdated => Get(nameof(CategoryUpdated));

        public static string CategoryRemoved => Get(nameof(CategoryRemoved));

        public static string CategoryPurposeUpdated => Get(nameof(CategoryPurposeUpdated));

        public static string TransactionTypeUpdated => Get(nameof(TransactionTypeUpdated));

        public static string UserUpdated => Get(nameof(UserUpdated));

        public static string UserDeleted => Get(nameof(UserDeleted));

        public static string RoleChanged => Get(nameof(RoleChanged));

        public static string UserPasswordChanged => Get(nameof(UserPasswordChanged));

        public static string PermissionGranted => Get(nameof(PermissionGranted));

        public static string PermissionRevoked => Get(nameof(PermissionRevoked));

        public static string ProvideOnePhoneOrEmail => Get(nameof(ProvideOnePhoneOrEmail));

        public static string ProvideOnlyPhoneOrOnlyEmail => Get(nameof(ProvideOnlyPhoneOrOnlyEmail));

        public static string ProvidePhoneOrEmail => Get(nameof(ProvidePhoneOrEmail));

        public static string PasswordsDoNotMatch => Get(nameof(PasswordsDoNotMatch));

        public static string InvalidOrExpiredCode => Get(nameof(InvalidOrExpiredCode));

        public static string EmailAlreadyRegistered => Get(nameof(EmailAlreadyRegistered));

        public static string PhoneAlreadyRegistered => Get(nameof(PhoneAlreadyRegistered));

        public static string InvalidEmail => Get(nameof(InvalidEmail));

        public static string InvalidPhone => Get(nameof(InvalidPhone));

        public static string UserNotProvided => Get(nameof(UserNotProvided));

        public static string PhoneAndEmailProvided => Get(nameof(PhoneAndEmailProvided));

        public static string InvalidCredentials => Get(nameof(InvalidCredentials));

        public static string UserWithoutValidRole => Get(nameof(UserWithoutValidRole));

        public static string ProvideGoogleIdToken => Get(nameof(ProvideGoogleIdToken));

        public static string GoogleLoginNotConfigured => Get(nameof(GoogleLoginNotConfigured));

        public static string InvalidGoogleLogin => Get(nameof(InvalidGoogleLogin));

        public static string AdminSignsInWithEmail => Get(nameof(AdminSignsInWithEmail));

        public static string TokenWithoutUserId => Get(nameof(TokenWithoutUserId));

        public static string UserNotFoundOrUnauthorized => Get(nameof(UserNotFoundOrUnauthorized));

        public static string InvalidOrExpiredRefreshToken => Get(nameof(InvalidOrExpiredRefreshToken));

        public static string EmailInMultipleAccounts => Get(nameof(EmailInMultipleAccounts));

        public static string PasswordConfirmationMismatch => Get(nameof(PasswordConfirmationMismatch));

        public static string CurrentPasswordIncorrect => Get(nameof(CurrentPasswordIncorrect));

        public static string AccountHasNoPassword => Get(nameof(AccountHasNoPassword));

        public static string AdminEmailOnly => Get(nameof(AdminEmailOnly));

        public static string EmailRequiredForAdmin => Get(nameof(EmailRequiredForAdmin));

        public static string PhoneRequiredForUser => Get(nameof(PhoneRequiredForUser));

        public static string RoleMustBeAdministratorOrUser => Get(nameof(RoleMustBeAdministratorOrUser));

        public static string UserNotAuthenticated => Get(nameof(UserNotAuthenticated));

        public static string CannotDeleteLastAdmin => Get(nameof(CannotDeleteLastAdmin));

        public static string CannotChangeOwnRole => Get(nameof(CannotChangeOwnRole));

        public static string CannotDemoteLastAdmin => Get(nameof(CannotDemoteLastAdmin));

        public static string InvalidPermission => Get(nameof(InvalidPermission));

        public static string UserNotFound => Get(nameof(UserNotFound));

        public static string UserAlreadyHasPermission(object a0) => Format(nameof(UserAlreadyHasPermission), a0);

        public static string CannotChangePurposeInUse => Get(nameof(CannotChangePurposeInUse));

        public static string CategoryInUse(object a0) => Format(nameof(CategoryInUse), a0);

        public static string NoPermissionCategories => Get(nameof(NoPermissionCategories));

        public static string CategoryAlreadyExists(object a0) => Format(nameof(CategoryAlreadyExists), a0);

        public static string NoPermissionEditCategory => Get(nameof(NoPermissionEditCategory));

        public static string ProvideTransactionUserId => Get(nameof(ProvideTransactionUserId));

        public static string NoPermissionListTransactions => Get(nameof(NoPermissionListTransactions));

        public static string NoPermissionEditTransaction => Get(nameof(NoPermissionEditTransaction));

        public static string CategoryNotAvailable => Get(nameof(CategoryNotAvailable));

        public static string TransactionTypePurposeMismatch => Get(nameof(TransactionTypePurposeMismatch));

        public static string PurposeCodeExists(object a0) => Format(nameof(PurposeCodeExists), a0);

        public static string TransactionTypeCodeExists(object a0) => Format(nameof(TransactionTypeCodeExists), a0);

        public static string SendAFile => Get(nameof(SendAFile));

        public static string UnsupportedFileType => Get(nameof(UnsupportedFileType));

        public static string DailyDocumentLimitReached => Get(nameof(DailyDocumentLimitReached));

        public static string ChargeAlreadyHandled => Get(nameof(ChargeAlreadyHandled));

        public static string DocumentNotWaitingPassword => Get(nameof(DocumentNotWaitingPassword));

        public static string PasswordAttemptsExhausted => Get(nameof(PasswordAttemptsExhausted));

        public static string WrongPasswordAttemptsLeft(object a0) => Format(nameof(WrongPasswordAttemptsLeft), a0);

        public static string WrongPasswordAttemptsExhausted => Get(nameof(WrongPasswordAttemptsExhausted));

        public static string NoPermissionDocument => Get(nameof(NoPermissionDocument));

        public static string FileNoLongerAvailable => Get(nameof(FileNoLongerAvailable));

        public static string GmailNotConfigured => Get(nameof(GmailNotConfigured));

        public static string ReconnectGmailForPassword => Get(nameof(ReconnectGmailForPassword));

        public static string EmailNoLongerAvailable => Get(nameof(EmailNoLongerAvailable));

        public static string NoPermissionCharge => Get(nameof(NoPermissionCharge));

        public static string NoPermissionCharges => Get(nameof(NoPermissionCharges));

        public static string ReturnAddressNotAllowed => Get(nameof(ReturnAddressNotAllowed));

        public static string ConnectGmailFirst => Get(nameof(ConnectGmailFirst));

        public static string GmailAccessExpired => Get(nameof(GmailAccessExpired));

        public static string ScanAlreadyRunning => Get(nameof(ScanAlreadyRunning));

        public static string WaitBetweenScans => Get(nameof(WaitBetweenScans));

        public static string NoPermissionScan => Get(nameof(NoPermissionScan));

        public static string NoPermissionSender => Get(nameof(NoPermissionSender));

        public static string NoPermissionGmail => Get(nameof(NoPermissionGmail));

        public static string McpTokenNameRequired => Get(nameof(McpTokenNameRequired));

        public static string InvalidTokenValidity => Get(nameof(InvalidTokenValidity));

        public static string McpTokenLimitReached(object a0) => Format(nameof(McpTokenLimitReached), a0);

        public static string NoPermissionMcpTokens => Get(nameof(NoPermissionMcpTokens));

        public static string ReasonIllegible => Get(nameof(ReasonIllegible));

        public static string ReasonRefused => Get(nameof(ReasonRefused));

        public static string ReasonPasswordProtected => Get(nameof(ReasonPasswordProtected));

        public static string ReasonPasswordExpired => Get(nameof(ReasonPasswordExpired));

        public static string ReasonGenericFailure => Get(nameof(ReasonGenericFailure));

        public static string ReasonPdfTooLarge(object a0) => Format(nameof(ReasonPdfTooLarge), a0);

        public static string VerificationBodyRegistration(object a0) => Format(nameof(VerificationBodyRegistration), a0);

        public static string VerificationBodyReset(object a0) => Format(nameof(VerificationBodyReset), a0);

        public static string VerificationSubjectRegistration => Get(nameof(VerificationSubjectRegistration));

        public static string VerificationSubjectReset => Get(nameof(VerificationSubjectReset));

        public static string IdentityDefaultError => Get(nameof(IdentityDefaultError));

        public static string IdentityPasswordTooShort(object a0) => Format(nameof(IdentityPasswordTooShort), a0);

        public static string IdentityPasswordRequiresDigit => Get(nameof(IdentityPasswordRequiresDigit));

        public static string IdentityPasswordRequiresLower => Get(nameof(IdentityPasswordRequiresLower));

        public static string IdentityPasswordRequiresUpper => Get(nameof(IdentityPasswordRequiresUpper));

        public static string IdentityPasswordRequiresNonAlphanumeric => Get(nameof(IdentityPasswordRequiresNonAlphanumeric));

        public static string IdentityPasswordRequiresUniqueChars(object a0) => Format(nameof(IdentityPasswordRequiresUniqueChars), a0);

        public static string IdentityConcurrencyFailure => Get(nameof(IdentityConcurrencyFailure));

        public static string IdentityDuplicateUserName(object a0) => Format(nameof(IdentityDuplicateUserName), a0);

        public static string IdentityInvalidUserName(object a0) => Format(nameof(IdentityInvalidUserName), a0);

        public static string IdentityDuplicateEmail(object a0) => Format(nameof(IdentityDuplicateEmail), a0);

        public static string IdentityInvalidEmail(object a0) => Format(nameof(IdentityInvalidEmail), a0);

        public static string IdentityDuplicateRoleName(object a0) => Format(nameof(IdentityDuplicateRoleName), a0);

        public static string IdentityInvalidRoleName(object a0) => Format(nameof(IdentityInvalidRoleName), a0);

        public static string IdentityUserAlreadyInRole(object a0) => Format(nameof(IdentityUserAlreadyInRole), a0);

        public static string IdentityUserNotInRole(object a0) => Format(nameof(IdentityUserNotInRole), a0);

        public static string IdentityUserAlreadyHasPassword => Get(nameof(IdentityUserAlreadyHasPassword));

        public static string IdentityUserLockoutNotEnabled => Get(nameof(IdentityUserLockoutNotEnabled));

        public static string IdentityLoginAlreadyAssociated => Get(nameof(IdentityLoginAlreadyAssociated));

        public static string IdentityRecoveryCodeRedemptionFailed => Get(nameof(IdentityRecoveryCodeRedemptionFailed));

        public static string CurrentPasswordRequired => Get(nameof(CurrentPasswordRequired));

        public static string PasswordRequired => Get(nameof(PasswordRequired));

        public static string PasswordMax100 => Get(nameof(PasswordMax100));

        public static string PasswordConfirmationRequired => Get(nameof(PasswordConfirmationRequired));

        public static string PasswordConfirmationRequiredNoPeriod => Get(nameof(PasswordConfirmationRequiredNoPeriod));

        public static string PasswordFieldRequired => Get(nameof(PasswordFieldRequired));

        public static string FirstNameMax30 => Get(nameof(FirstNameMax30));

        public static string FirstNameRequired => Get(nameof(FirstNameRequired));

        public static string LastNameMax70 => Get(nameof(LastNameMax70));

        public static string LastNameRequired => Get(nameof(LastNameRequired));

        public static string AgeRequired => Get(nameof(AgeRequired));

        public static string AgeRange => Get(nameof(AgeRange));

        public static string CodeRequired => Get(nameof(CodeRequired));

        public static string CodeInvalid => Get(nameof(CodeInvalid));

        public static string DescriptionRequired => Get(nameof(DescriptionRequired));

        public static string DescriptionMax255 => Get(nameof(DescriptionMax255));

        public static string DescriptionMax500 => Get(nameof(DescriptionMax500));

        public static string CategoryPurposeRequired => Get(nameof(CategoryPurposeRequired));

        public static string AmountRange => Get(nameof(AmountRange));

        public static string DueDateRequired => Get(nameof(DueDateRequired));

        public static string CategoryRequired => Get(nameof(CategoryRequired));

        public static string IssuerMax200 => Get(nameof(IssuerMax200));

        public static string DocumentPasswordRequired => Get(nameof(DocumentPasswordRequired));

        public static string DocumentPasswordLength => Get(nameof(DocumentPasswordLength));

        public static string McpTokenNameMax100 => Get(nameof(McpTokenNameMax100));

        public static string UserIdMax450 => Get(nameof(UserIdMax450));

        public static string TransactionTypeRequired => Get(nameof(TransactionTypeRequired));

        public static string RoleRequired => Get(nameof(RoleRequired));

        public static string EmailMax256 => Get(nameof(EmailMax256));

        public static string PhoneNumberRequired => Get(nameof(PhoneNumberRequired));

        public static string PhoneNumberInvalid => Get(nameof(PhoneNumberInvalid));

        public static string CategoryIdOrNewNameRequired => Get(nameof(CategoryIdOrNewNameRequired));

        public static string UseExistingTargetRequired => Get(nameof(UseExistingTargetRequired));

        public static string ChargeNotUsableAsExisting => Get(nameof(ChargeNotUsableAsExisting));

        public static string CannotUseSameCharge => Get(nameof(CannotUseSameCharge));

        public static string UnsupportedCurrency => Get(nameof(UnsupportedCurrency));

        public static string AmountDecimalsForCurrency(object a0, object a1) => Format(nameof(AmountDecimalsForCurrency), a0, a1);

        public static string NoExchangeRateAvailable => Get(nameof(NoExchangeRateAvailable));

        public static string EntityRecurringTransaction => Get(nameof(EntityRecurringTransaction));

        public static string RecurringTransactionUpdated => Get(nameof(RecurringTransactionUpdated));

        public static string RecurringTransactionReplaced => Get(nameof(RecurringTransactionReplaced));

        public static string RecurringEffectiveDateAfterEnd => Get(nameof(RecurringEffectiveDateAfterEnd));

        public static string RecurringNotActive => Get(nameof(RecurringNotActive));

        public static string RecurringTransactionPaused => Get(nameof(RecurringTransactionPaused));

        public static string RecurringTransactionResumed => Get(nameof(RecurringTransactionResumed));

        public static string NoPermissionListRecurringTransactions => Get(nameof(NoPermissionListRecurringTransactions));

        public static string NoPermissionEditRecurringTransaction => Get(nameof(NoPermissionEditRecurringTransaction));

        public static string RecurringEndDateBeforeStartDate => Get(nameof(RecurringEndDateBeforeStartDate));

        public static string RecurringStartDateTooOld => Get(nameof(RecurringStartDateTooOld));

        public static string RecurringDayValueInvalid => Get(nameof(RecurringDayValueInvalid));

        public static string RecurringDayRuleInvalid => Get(nameof(RecurringDayRuleInvalid));

        public static string RecurringAlreadyPaused => Get(nameof(RecurringAlreadyPaused));

        public static string RecurringAlreadyActive => Get(nameof(RecurringAlreadyActive));

        public static string RecurringEnded => Get(nameof(RecurringEnded));

        public static string AssistantTextRequired => Get(nameof(AssistantTextRequired));

        public static string AssistantTextMax500 => Get(nameof(AssistantTextMax500));

        public static string AssistantUnavailable => Get(nameof(AssistantUnavailable));

        public static string AssistantDailyLimit(object a0) => Format(nameof(AssistantDailyLimit), a0);
    }
}
