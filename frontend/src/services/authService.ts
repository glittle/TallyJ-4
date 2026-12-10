import {
  postApiAuthLogin,
  getApiAuthSignInCapabilities,
  postApiAuthForgotPassword,
  postApiAuthResetPassword,
  postApiAuthSetup2Fa,
  postApiAuthEnable2Fa,
  postApiAuthDisable2Fa,
  getApiAuth2FaStatus,
  postApiAuthGoogleOneTap,
  postApiAuthTelegram,
  postApiAuthFacebook,
  postApiAuthKakao,
  postApiAuthLogout,
  postApiAuthTellerLogin,
  postApiAuthVerifyEmail,
  postApiAuthVerify2Fa,
  postApiAccountChangeDisplayName,
  getApiAccountGetMyProfile,
  postApiAccountRequestEmailChange,
  postApiAuthConfirmEmailChange,
  getApiAuthAccountInvite,
  postApiAuthRegisterWithInvite,
  postApiAuthRegisterAccount,
  getApiAccountOwnerRestriction,
  postApiAccountOwnerRestrictionRequestReview,
  postApiAccountOwnerTestCode,
} from "@/api/gen/configService";
import type {
  AccountUserProfileDto,
  AuthGoogleOneTapRequest as GoogleOneTapRequest,
  AuthLoginRequest as LoginRequest,
  ConfigurationSignInCapabilitySet,
} from "@/api/gen/configService/types.gen";
import { turnstileHeaders } from "@/domain/turnstile";
import type { TelegramLoginRequest } from "../types";

export interface OfficerSignInCapabilities {
  local: boolean;
  google: boolean;
  facebook: boolean;
  kakao: boolean;
  telegram: boolean;
}

export interface VoterSignInCapabilities {
  google: boolean;
  facebook: boolean;
  kakao: boolean;
  telegram: boolean;
  emailCode: boolean;
  phoneCode: boolean;
  sms: boolean;
  voice: boolean;
  whatsApp: boolean;
  directCode: boolean;
}

export interface TurnstileClientConfig {
  enabled: boolean;
  siteKey: string | null;
}

export interface SignInCapabilityResponse {
  officers: OfficerSignInCapabilities;
  voters: VoterSignInCapabilities;
  /** True when this host offers at least one voter login. */
  onlineVotingSupported?: boolean;
  turnstile?: TurnstileClientConfig;
}

export interface AuthResponse {
  email: string;
  name?: string;
  authMethod?: string;
  requires2FA: boolean;
  requiresEmailVerification?: boolean;
}

export interface TwoFactorSetupResponse {
  secret: string;
  qrCodeDataUrl: string;
}

export interface OwnerRestriction {
  status?: string | null;
  note?: string | null;
  reviewRequestedAt?: string | Date | null;
  nextRequestAt?: string | Date | null;
  canRequestReview?: boolean;
  blocksSends?: boolean;
  sendsFrozen?: boolean;
}

export interface UserProfile {
  id?: string | null;
  userName?: string | null;
  displayName?: string | null;
  email?: string | null;
  emailConfirmed?: boolean;
  pendingEmail?: string | null;
  authMethod?: string | null;
  canChangeEmail?: boolean;
}

function unwrapProfile(response: {
  data?: { data?: AccountUserProfileDto } | AccountUserProfileDto | null;
}): UserProfile {
  const outer = response.data as { data?: UserProfile } | UserProfile | null;
  if (outer && typeof outer === "object" && "data" in outer && outer.data) {
    return outer.data as UserProfile;
  }
  return (outer ?? {}) as UserProfile;
}

export const authService = {
  async peekAccountInvite(token: string): Promise<{ valid: boolean }> {
    const response = await getApiAuthAccountInvite({
      query: { token },
      throwOnError: true,
    });
    return response.data as { valid: boolean };
  },

  async register(
    data: {
      email: string;
      displayName: string;
      password: string;
      confirmPassword: string;
    },
    turnstileToken?: string,
  ): Promise<AuthResponse> {
    const response = await postApiAuthRegisterAccount({
      body: data,
      headers: turnstileHeaders(turnstileToken),
      throwOnError: true,
    });
    return response.data as AuthResponse;
  },

  async getOwnerRestriction(): Promise<OwnerRestriction> {
    const response = await getApiAccountOwnerRestriction({
      throwOnError: true,
    });
    const body = response.data as
      | { data?: OwnerRestriction }
      | OwnerRestriction;
    if (body && typeof body === "object" && "data" in body && body.data) {
      return body.data;
    }
    return (body ?? {}) as OwnerRestriction;
  },

  async sendOwnerTestCode(): Promise<void> {
    await postApiAccountOwnerTestCode({
      throwOnError: true,
    });
  },

  async requestOwnerReview(): Promise<OwnerRestriction> {
    const response = await postApiAccountOwnerRestrictionRequestReview({
      throwOnError: true,
    });
    const body = response.data as
      | { data?: OwnerRestriction }
      | OwnerRestriction;
    if (body && typeof body === "object" && "data" in body && body.data) {
      return body.data;
    }
    return (body ?? {}) as OwnerRestriction;
  },

  async registerWithInvite(
    data: {
      token: string;
      email: string;
      displayName: string;
      password: string;
      confirmPassword: string;
    },
    turnstileToken?: string,
  ): Promise<AuthResponse> {
    const response = await postApiAuthRegisterWithInvite({
      body: data,
      headers: turnstileHeaders(turnstileToken),
      throwOnError: true,
    });
    return response.data as AuthResponse;
  },

  async getSignInCapabilities(): Promise<SignInCapabilityResponse> {
    const response = await getApiAuthSignInCapabilities({
      throwOnError: true,
    });
    const data = response.data as ConfigurationSignInCapabilitySet;
    const turnstileOn =
      data.turnstile?.enabled === true && !!data.turnstile.siteKey;
    return {
      onlineVotingSupported: data.onlineVotingSupported === true,
      turnstile: {
        enabled: turnstileOn,
        siteKey: turnstileOn ? (data.turnstile?.siteKey ?? null) : null,
      },
      officers: {
        local: data.officers?.local === true,
        google: data.officers?.google === true,
        facebook: data.officers?.facebook === true,
        kakao: data.officers?.kakao === true,
        telegram: data.officers?.telegram === true,
      },
      voters: {
        google: data.voters?.google === true,
        facebook: data.voters?.facebook === true,
        kakao: data.voters?.kakao === true,
        telegram: data.voters?.telegram === true,
        emailCode: data.voters?.emailCode === true,
        phoneCode: data.voters?.phoneCode === true,
        sms: data.voters?.sms === true,
        voice: data.voters?.voice === true,
        whatsApp: data.voters?.whatsApp === true,
        directCode: data.voters?.directCode === true,
      },
    };
  },

  async login(data: LoginRequest): Promise<AuthResponse> {
    const response = await postApiAuthLogin({
      body: data,
      throwOnError: true,
    });
    return response.data as AuthResponse;
  },

  async verify2FA(data: {
    email: string;
    password: string;
    code: string;
  }): Promise<AuthResponse> {
    const response = await postApiAuthVerify2Fa({
      body: data,
      throwOnError: true,
    });
    return response.data as AuthResponse;
  },

  async forgotPassword(email: string, turnstileToken?: string): Promise<void> {
    await postApiAuthForgotPassword({
      body: { email },
      headers: turnstileHeaders(turnstileToken),
      throwOnError: true,
    });
  },

  async resetPassword(
    email: string,
    token: string,
    newPassword: string,
    confirmPassword: string,
    turnstileToken?: string,
  ): Promise<void> {
    await postApiAuthResetPassword({
      body: {
        email,
        token,
        newPassword,
        confirmPassword,
      },
      headers: turnstileHeaders(turnstileToken),
      throwOnError: true,
    });
  },

  async verifyEmail(email: string, token: string): Promise<void> {
    await postApiAuthVerifyEmail({
      body: { email, token },
      throwOnError: true,
    });
  },

  async setup2FA(): Promise<TwoFactorSetupResponse> {
    const response = await postApiAuthSetup2Fa({
      throwOnError: true,
    });
    return response.data as TwoFactorSetupResponse;
  },

  async enable2FA(code: string): Promise<void> {
    await postApiAuthEnable2Fa({
      body: { code },
      throwOnError: true,
    });
  },

  async disable2FA(password: string, code: string): Promise<void> {
    await postApiAuthDisable2Fa({
      body: { password, code },
      throwOnError: true,
    });
  },

  async updateDisplayName(displayName: string): Promise<UserProfile> {
    const response = await postApiAccountChangeDisplayName({
      body: { displayName },
      throwOnError: true,
    });
    return unwrapProfile(response);
  },

  async getMyProfile(): Promise<UserProfile> {
    const response = await getApiAccountGetMyProfile({
      throwOnError: true,
    });
    return unwrapProfile(response);
  },

  async requestEmailChange(
    newEmail: string,
    currentPassword: string,
  ): Promise<void> {
    await postApiAccountRequestEmailChange({
      body: { newEmail, currentPassword },
      throwOnError: true,
    });
  },

  async confirmEmailChange(params: {
    token?: string;
    code?: string;
  }): Promise<void> {
    // Auth endpoint is [AllowAnonymous] so email-link confirmation works without a session.
    await postApiAuthConfirmEmailChange({
      body: params,
      throwOnError: true,
    });
  },

  async get2FAStatus(): Promise<{
    isEnabled: boolean;
    method: string | null;
  }> {
    const response = await getApiAuth2FaStatus();
    return response.data as { isEnabled: boolean; method: string | null };
  },

  async googleOneTap(credential: string): Promise<AuthResponse> {
    const response = await postApiAuthGoogleOneTap({
      body: { credential } as GoogleOneTapRequest,
      throwOnError: true,
    });

    return response.data as AuthResponse;
  },

  async telegramLogin(data: TelegramLoginRequest): Promise<AuthResponse> {
    const response = await postApiAuthTelegram({
      // hey-api types int64 as bigint; a real BigInt would JSON-stringify as a string.
      body: {
        ...data,
        id: data.id as unknown as bigint,
        authDate: data.authDate as unknown as bigint,
      },
      throwOnError: true,
    });
    return response.data as AuthResponse;
  },

  async facebookLogin(accessToken: string): Promise<AuthResponse> {
    const response = await postApiAuthFacebook({
      body: { accessToken },
      throwOnError: true,
    });
    return response.data as AuthResponse;
  },

  async kakaoLogin(accessToken: string): Promise<AuthResponse> {
    const response = await postApiAuthKakao({
      body: { accessToken },
      throwOnError: true,
    });
    return response.data as AuthResponse;
  },

  async logout(): Promise<void> {
    await postApiAuthLogout({
      throwOnError: true,
    });
  },

  async tellerLogin(
    electionGuid: string,
    accessCode: string,
    turnstileToken?: string,
  ): Promise<{ electionGuid: string; electionName: string }> {
    const response = await postApiAuthTellerLogin({
      body: { electionGuid, accessCode },
      headers: turnstileHeaders(turnstileToken),
      throwOnError: true,
    });
    return response.data as { electionGuid: string; electionName: string };
  },
};

export type { LoginRequest };
