import { HttpClient } from '@angular/common/http';
import { Injectable } from '@angular/core';
import { IsAuthenticatedResponse } from '../../types/responses/IsAuthenticatedResponse';
import {Observable} from "rxjs";
import {ConfigService} from "../common/config.service";

@Injectable({
  providedIn: 'root'
})
export class AuthorizationApiService {
  private readonly authorizationRoute = "api/";
  private readonly baseUrl: string;

  constructor(
      private _httpClient: HttpClient,
      configService: ConfigService
  ) {
    this.baseUrl = configService.getServerUrl();
  }

  //paths
  public getLoginPathForRedirection = () => this.baseUrl + this.authorizationRoute + "login";
  public getLogoutPathForRedirection = () => this.baseUrl + this.authorizationRoute + "logout";

  //requests

  // GET api/isAuthenticated
  public getIsAuthenticated() : Observable<IsAuthenticatedResponse> {
    return this._httpClient.get<IsAuthenticatedResponse>(
      this.baseUrl + this.authorizationRoute + "isAuthenticated",
      { withCredentials: true }
    );
  }
}
