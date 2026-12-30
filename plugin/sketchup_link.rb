require 'sketchup.rb'
require 'json'
require 'securerandom'
require 'socket'
require 'thread'
require 'net/http'
require 'uri'

require_relative 'su_link/hash_utils'
require_relative 'su_link/edit_context'
require_relative 'su_link/objects/base_object'
require_relative 'su_link/objects/panel_face'
require_relative 'su_link/objects/drilling'
require_relative 'su_link/objects/cutout'
require_relative 'su_link/objects/panel'
require_relative 'su_link/objects/panel_container'
require_relative 'su_link/object_registry'
require_relative 'su_link/sync_queue'
require_relative 'su_link/selection_notifier'
require_relative 'su_link/face_highlight_overlay'
require_relative 'su_link/project_sync'
require_relative 'su_link/observers'
require_relative 'su_link/commands/open_session'
require_relative 'su_link/commands/close_session'
require_relative 'su_link/commands/add_panel'
require_relative 'su_link/commands/add_panels_batch'
require_relative 'su_link/commands/add_panel_container'
require_relative 'su_link/commands/move_to_container'
require_relative 'su_link/commands/list_objects'
require_relative 'su_link/commands/get_object'
require_relative 'su_link/commands/update_object'
require_relative 'su_link/commands/delete_object'
require_relative 'su_link/commands/get_selected_panel_container'
require_relative 'su_link/commands/load_project'
require_relative 'su_link/commands/unload_project'
require_relative 'su_link/commands/save_project'
require_relative 'su_link/commands/create_project_panel_container'
require_relative 'su_link/commands/add_project_panel'
require_relative 'su_link/commands/select_object'
require_relative 'su_link/commands/set_object_visibility'
require_relative 'su_link/commands/copy_project_panel_container'
require_relative 'su_link/commands/rotate_panel'
require_relative 'su_link/commands/sync_panel_drillings'
require_relative 'su_link/commands/sync_panel_cutouts'
require_relative 'su_link/commands/export_layout_drawing'

module SketchupLink
  DEFAULT_WIDTH_MM = 600
  DEFAULT_HEIGHT_MM = 400
  DEFAULT_THICKNESS_MM = 18

  HOST = '127.0.0.1'
  PORT = 43125
  IDLE_POLL_SECONDS = 0.05
  HOT_WINDOW_SECONDS = 0.5
  # load_project sends a whole project in one request (about 0.5 KB per panel).
  MAX_REQUEST_BYTES = 8 * 1024 * 1024
  MAX_SESSIONS = 32
  SESSION_TTL_SECONDS = 28_800
  COMMAND_HANDLERS = {
    'open_session' => Commands::OpenSession,
    'close_session' => Commands::CloseSession,
    'add_panel' => Commands::AddPanel,
    'add_panels_batch' => Commands::AddPanelsBatch,
    'add_panel_container' => Commands::AddPanelContainer,
    'move_to_container' => Commands::MoveToContainer,
    'list_objects' => Commands::ListObjects,
    'get_object' => Commands::GetObject,
    'update_object' => Commands::UpdateObject,
    'delete_object' => Commands::DeleteObject,
    'get_selected_panel_container' => Commands::GetSelectedPanelContainer,
    'load_project' => Commands::LoadProject,
    'unload_project' => Commands::UnloadProject,
    'save_project' => Commands::SaveProject,
    'create_project_panel_container' => Commands::CreateProjectPanelContainer,
    'add_project_panel' => Commands::AddProjectPanel,
    'select_object' => Commands::SelectObject,
    'set_object_visibility' => Commands::SetObjectVisibility,
    'copy_project_panel_container' => Commands::CopyProjectPanelContainer,
    'rotate_panel' => Commands::RotatePanel,
    'sync_panel_drillings' => Commands::SyncPanelDrillings,
    'sync_panel_cutouts' => Commands::SyncPanelCutouts,
    'export_layout_drawing' => Commands::ExportLayoutDrawing
  }.freeze

  @request_queue ||= Queue.new
  @session_tokens ||= {}
  @objects ||= ObjectRegistry.new
  @hot_until ||= 0.0

  class << self
    def object_registry
      @objects
    end

    def add_object(object)
      @objects.add(object)
    end

    # Subscribes to the model and rebuilds Ruby objects from its groups
    # (AttributeDictionary 'SketchupLink') without recreating geometry.
    def attach_model(model)
      return unless model

      @model_observer ||= Observers::ModelObserver.new
      model.remove_observer(@model_observer)
      model.add_observer(@model_observer)
      observe_selection(model)
      FaceHighlightOverlay.attach(model)
      @objects.reload_from_model(model)
      SelectionNotifier.schedule
    rescue StandardError => error
      puts "SketchUp Link could not load objects from the model: #{error.class}: #{error.message}"
    end

    def observe_selection(model = Sketchup.active_model)
      selection = model&.selection
      return unless selection

      @selection_observer ||= Observers::SelectionObserver.new
      selection.remove_observer(@selection_observer)
      selection.add_observer(@selection_observer)
    end

    def observe_entities(entities)
      @entities_observer ||= Observers::EntitiesObserver.new
      @observed_entities ||= {}.compare_by_identity
      return if @observed_entities[entities]

      entities.add_observer(@entities_observer)
      @observed_entities[entities] = true
    end

    def start_bridge
      observe_selection(Sketchup.active_model)
      return true if @server

      server = TCPServer.new(HOST, PORT)
      @session_tokens.clear
      @server = server
      @hot_until = 0.0
      @server_thread = Thread.new(server) { |tcp_server| accept_commands(tcp_server) }
      schedule_next_poll
      true
    rescue Errno::EADDRINUSE
      @server = nil
      raise "Port #{PORT} is already in use."
    end

    def stop_bridge
      return unless @server

      @server.close
      @server = nil
      @hot_until = 0.0
      @session_tokens.clear
      UI.stop_timer(@timer_id) if @timer_id
      @timer_id = nil
      reject_pending_requests
    end

    def show_bridge_details
      start_bridge
      UI.messagebox(
        "Local bridge is running at #{HOST}:#{PORT}.\n" \
        'Connect with the C# client. Commands are handled by separate command classes.'
      )
    rescue StandardError => error
      UI.messagebox("Could not start the local bridge: #{error.message}")
    end

    def stop_bridge_from_menu
      stop_bridge
      UI.messagebox('Local bridge stopped.')
    rescue StandardError => error
      UI.messagebox("Could not stop the local bridge: #{error.message}")
    end

    def show_panel_containers_page
      unless @panel_containers_dialog
        @panel_containers_dialog = UI::HtmlDialog.new(
          dialog_title: 'Panel Containers',
          preferences_key: 'SketchupLink.PanelContainers',
          scrollable: true,
          resizable: true,
          width: 680,
          height: 560
        )
        @panel_containers_dialog.set_url('http://127.0.0.1:43126/')
      end
      @panel_containers_dialog.center
      @panel_containers_dialog.show
    end

    def create_default_panel
      Commands::AddPanel.new.create_panel(
        width_mm: DEFAULT_WIDTH_MM,
        height_mm: DEFAULT_HEIGHT_MM,
        thickness_mm: DEFAULT_THICKNESS_MM
      )
    rescue StandardError => error
      UI.messagebox("Could not create panel: #{error.message}")
    end

    def create_session
      open_session
    end

    def authenticate_session(session_token)
      verify_session(session_token)
    end

    def close_session(session_token)
      verify_session(session_token)
      @session_tokens.delete(session_token)
      { ok: true, command: 'close_session' }
    end

    private

    def accept_commands(server)
      loop do
        client = server.accept
        handle_client(client)
      end
    rescue IOError, Errno::EBADF
      nil
    rescue StandardError => error
      puts "SketchUp Link bridge stopped unexpectedly: #{error.message}"
    end

    def handle_client(client)
      response = if IO.select([client], nil, nil, 5)
        line = client.gets("\n", MAX_REQUEST_BYTES + 1)
        if line.nil? || !line.end_with?("\n") || line.bytesize > MAX_REQUEST_BYTES
          { ok: false, error: "Request must be one newline-terminated JSON line under #{MAX_REQUEST_BYTES} bytes." }
        else
          request = JSON.parse(line, symbolize_names: true)
          if request.is_a?(Hash)
            reply_queue = Queue.new
            @request_queue << [request, reply_queue]
            reply_queue.pop
          else
            { ok: false, error: 'Request must be a JSON object.' }
          end
        end
      else
        { ok: false, error: 'Timed out waiting for a request.' }
      end

      client.write(JSON.generate(response) + "\n")
    rescue JSON::ParserError
      client.write(JSON.generate(ok: false, error: 'Invalid JSON.') + "\n")
    rescue IOError, SystemCallError
      nil
    ensure
      client.close unless client.closed?
    end

    def schedule_next_poll
      return unless @server

      UI.stop_timer(@timer_id) if @timer_id
      now = Process.clock_gettime(Process::CLOCK_MONOTONIC)
      delay = (!@request_queue.empty? || now < (@hot_until || 0.0)) ? 0.0 : IDLE_POLL_SECONDS
      @timer_id = UI.start_timer(delay, false) { process_next_request }
    end

    def process_next_request
      @timer_id = nil
      request, reply_queue = @request_queue.pop(true)
      @hot_until = Process.clock_gettime(Process::CLOCK_MONOTONIC) + HOT_WINDOW_SECONDS
      reply_queue << execute_request(request)
      # Commands may register objects after their operation was committed.
      SyncQueue.flush
    rescue ThreadError
      nil
    rescue StandardError => error
      puts "SketchUp Link command failed: #{error.class}: #{error.message}"
      reply_queue << { ok: false, error: error.message } if reply_queue
    ensure
      schedule_next_poll
    end

    def execute_request(request)
      handler_class = COMMAND_HANDLERS[request[:command]]
      raise ArgumentError, "Unsupported command: #{request[:command]}" unless handler_class

      handler_class.new.execute(request)
    end

    def open_session
      expire_sessions
      raise 'Maximum number of active sessions reached.' if @session_tokens.length >= MAX_SESSIONS

      session_token = SecureRandom.hex(32)
      @session_tokens[session_token] = Time.now + SESSION_TTL_SECONDS
      { ok: true, command: 'open_session', session_token: session_token }
    end

    def verify_session(session_token)
      expire_sessions
      unless session_token.is_a?(String) && @session_tokens.key?(session_token)
        raise 'Invalid or expired session.'
      end
    end

    def expire_sessions
      now = Time.now
      @session_tokens.delete_if { |_token, expires_at| expires_at <= now }
    end

    def reject_pending_requests
      loop do
        _request, reply_queue = @request_queue.pop(true)
        reply_queue << { ok: false, error: 'Bridge stopped.' }
      end
    rescue ThreadError
      nil
    end
  end

  unless @menu_items_installed
    menu = UI.menu('Extensions')
    menu.add_item('Create Default Panel') { self.create_default_panel }
    menu.add_item('Panel Containers') { self.show_panel_containers_page }
    menu.add_item('Start Local Command Bridge') { self.show_bridge_details }
    menu.add_item('Stop Local Command Bridge') { self.stop_bridge_from_menu }
    @menu_items_installed = true
  end

  unless @app_observer
    @app_observer = Observers::AppObserver.new
    Sketchup.add_observer(@app_observer)
    attach_model(Sketchup.active_model)
  end

  SyncQueue.start
end
